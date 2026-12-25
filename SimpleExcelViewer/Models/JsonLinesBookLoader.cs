using Microsoft.Win32.SafeHandles;
using SimpleExcelViewer.Interfaces;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace SimpleExcelViewer.Models;

/// <summary>
/// JSON Lines（.jsonl / .ndjson）加载器：每行一个 JSON 值，顶层对象的键按首次出现顺序成为列，
/// 嵌套对象 / 数组保留原始 JSON 文本；非对象行放入 "value" 列。
/// 首屏先解析 512 KB，大文件后台采用只读 MemoryMappedFile 零拷贝滑动窗口 + UTF-8 键名零分配匹配 + ASCII 短字符串池去重。
/// </summary>
internal static class JsonLinesBookLoader {
	private const int ChunkBytes = 8 * 1024 * 1024;
	private const int MappedWindowBytes = 16 * 1024 * 1024;
	private const long UiNotifyIntervalMs = 65;
	private const string ScalarColumnName = "value";

	public static Task<ITableBook> OpenAsync(string filePath, TableOpenOptions options, CancellationToken externalToken) {
		return Task.Run(() => Open(filePath, options, externalToken), externalToken);
	}

	private sealed class ColumnRegistry {
		private readonly record struct Utf8KeyEntry(byte[] Utf8Bytes, int ColumnIndex);

		private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);
		private readonly List<string> _names = [];
		private readonly List<string> _pendingNew = [];
		private readonly List<Utf8KeyEntry>[] _utf8Buckets = new List<Utf8KeyEntry>[64];

		public int Count => _names.Count;

		public int GetOrAdd(string name) {
			if (!_indices.TryGetValue(name, out int idx)) {
				idx = _names.Count;
				_indices[name] = idx;
				_names.Add(name);
				_pendingNew.Add(name);
				RegisterUtf8Bucket(Encoding.UTF8.GetBytes(name), idx);
			}
			return idx;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int GetOrAddProperty(ref Utf8JsonReader reader) {
			if (!reader.ValueIsEscaped) {
				ReadOnlySpan<byte> raw = reader.ValueSpan;
				int bucketIdx = ComputeBucket(raw);
				List<Utf8KeyEntry>? bucket = _utf8Buckets[bucketIdx];
				if (bucket is not null) {
					for (int i = 0; i < bucket.Count; i++) {
						Utf8KeyEntry entry = bucket[i];
						if (raw.SequenceEqual(entry.Utf8Bytes)) {
							return entry.ColumnIndex;
						}
					}
				}
			}
			return GetOrAdd(reader.GetString() ?? string.Empty);
		}

		private void RegisterUtf8Bucket(byte[] utf8, int colIndex) {
			int bucketIdx = ComputeBucket(utf8);
			List<Utf8KeyEntry>? bucket = _utf8Buckets[bucketIdx];
			if (bucket is null) {
				bucket = new List<Utf8KeyEntry>(2);
				_utf8Buckets[bucketIdx] = bucket;
			}
			bucket.Add(new Utf8KeyEntry(utf8, colIndex));
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int ComputeBucket(ReadOnlySpan<byte> utf8) {
			if (utf8.IsEmpty) {
				return 0;
			}
			uint h = (uint)utf8.Length * 2654435761u;
			h ^= utf8[0];
			h ^= (uint)utf8[^1] << 8;
			return (int)((h ^ (h >> 6)) & 63u);
		}

		public string[] TakeAllNames() {
			_pendingNew.Clear();
			return [.. _names];
		}

		public List<string> TakePendingNew() {
			List<string> result = [.. _pendingNew];
			_pendingNew.Clear();
			return result;
		}
	}

	/// <summary>
	/// 单线程解析期复用的行工作区与短 ASCII 字符串去重池（避免百万行下每行分配 List 与海量重复短字符串）。
	/// </summary>
	private sealed class LineParseScratch {
		private const int PoolSize = 4096;
		private const int PoolMask = PoolSize - 1;
		private const int MaxPooledAsciiLength = 24;
		private static readonly string[] SmallIntegers = CreateSmallIntegers();

		public (int Index, string Value)[] Cells = new (int Index, string Value)[32];
		private readonly string?[] _asciiPool = new string?[PoolSize];

		private static string[] CreateSmallIntegers() {
			string[] table = new string[1000];
			for (int i = 0; i < table.Length; i++) {
				table[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
			}
			return table;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void SetCell(int pos, int colIndex, string value) {
			if (pos >= Cells.Length) {
				Array.Resize(ref Cells, Cells.Length * 2);
			}
			Cells[pos] = (colIndex, value);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public string DecodeNumber(ReadOnlySpan<byte> utf8) {
			if (utf8.Length is >= 1 and <= 3) {
				int val = 0;
				bool allDigits = true;
				for (int i = 0; i < utf8.Length; i++) {
					uint d = (uint)(utf8[i] - (byte)'0');
					if (d > 9) {
						allDigits = false;
						break;
					}
					val = (val * 10) + (int)d;
				}
				if (allDigits && (utf8.Length == 1 || utf8[0] != (byte)'0')) {
					return SmallIntegers[val];
				}
			}
			return Encoding.UTF8.GetString(utf8);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public string DecodeUtf8OrPoolAscii(ReadOnlySpan<byte> utf8) {
			if (utf8.IsEmpty) {
				return string.Empty;
			}
			if (utf8.Length <= MaxPooledAsciiLength && Ascii.IsValid(utf8)) {
				uint hash = 2166136261u;
				for (int i = 0; i < utf8.Length; i++) {
					hash = (hash ^ utf8[i]) * 16777619u;
				}
				int slot = (int)(hash & PoolMask);
				string? cached = _asciiPool[slot];
				if (cached is not null && cached.Length == utf8.Length && Ascii.Equals(utf8, cached)) {
					return cached;
				}
				string created = Encoding.UTF8.GetString(utf8);
				_asciiPool[slot] = created;
				return created;
			}
			return Encoding.UTF8.GetString(utf8);
		}
	}

	private static ITableBook Open(string filePath, TableOpenOptions options, CancellationToken externalToken) {
		using SafeFileHandle handle = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
		long fileLength = RandomAccess.GetLength(handle);
		int sampleLen = (int)Math.Min(fileLength, TableBookLoader.FirstScreenPreviewBytes);
		byte[] sample = sampleLen > 0 ? GC.AllocateUninitializedArray<byte>(sampleLen) : [];
		int read = sampleLen > 0 ? RandomAccess.Read(handle, sample, 0) : 0;
		int bom = read >= 3 && sample[0] == 0xEF && sample[1] == 0xBB && sample[2] == 0xBF ? 3 : 0;
		bool entire = read == fileLength;

		ColumnRegistry columns = new();
		LineParseScratch scratch = new();
		List<string[]> rows = [];
		int consumed = ParseLines(sample.AsSpan(0, read), bom, entire, columns, scratch, rows);

		StringPageTableData table = new(Path.GetFileNameWithoutExtension(filePath));
		table.InitializeColumns(columns.TakeAllNames());
		table.AppendRowsBatch(rows, notify: false);

		LoadedTableBook book = new(filePath, TableFileKind.JsonLines, "JSONL", options, [table], hasBackgroundWork: !entire, externalToken) {
			EncodingName = "UTF-8",
		};
		if (entire) {
			table.MarkCompleted(true);
			return book;
		}

		_ = Task.Run(() => IndexRemaining(filePath, consumed, table, columns, scratch, book));
		return book;
	}

	private static void IndexRemaining(
		string filePath,
		long offset,
		StringPageTableData table,
		ColumnRegistry columns,
		LineParseScratch scratch,
		LoadedTableBook book
	) {
		Stopwatch sw = Stopwatch.StartNew();
		try {
			if (MemoryMappedByteSource.TryOpen(filePath, TableBookLoader.MemoryMapThresholdBytes, out MemoryMappedByteSource? mapped)) {
				using (mapped) {
					if (IndexRemainingMapped(mapped, offset, table, columns, scratch, book, sw)) {
						FinishBook(table, book, sw);
						return;
					}
				}
			}

			using SafeFileHandle handle = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
			long fileLength = RandomAccess.GetLength(handle);
			byte[] carry = [];
			long cursor = offset;
			long lastNotify = 0;

			while (cursor < fileLength && !book.Token.IsCancellationRequested) {
				int toRead = (int)Math.Min(ChunkBytes, fileLength - cursor);
				byte[] buffer = GC.AllocateUninitializedArray<byte>(carry.Length + toRead);
				carry.CopyTo(buffer, 0);
				int n = RandomAccess.Read(handle, buffer.AsSpan(carry.Length, toRead), cursor);
				if (n <= 0) {
					break;
				}
				cursor += n;
				int valid = carry.Length + n;
				bool last = cursor >= fileLength;

				List<string[]> rows = new(8192);
				int consumed = ParseLines(buffer.AsSpan(0, valid), 0, last, columns, scratch, rows, book.Token);
				carry = consumed < valid ? buffer.AsSpan(consumed, valid - consumed).ToArray() : [];

				table.AppendColumns(columns.TakePendingNew());
				bool notify = (last && !book.Token.IsCancellationRequested) || sw.ElapsedMilliseconds - lastNotify >= UiNotifyIntervalMs;
				table.AppendRowsBatch(rows, notify);
				if (notify) {
					lastNotify = sw.ElapsedMilliseconds;
					double mbps = (cursor - offset) / (1024.0 * 1024.0) / Math.Max(0.001, sw.Elapsed.TotalSeconds);
					book.UpdateStatus(new TableLoadStatus(TableLoadStage.Indexing, table.RowCount, (double)cursor / fileLength, mbps, sw.ElapsedMilliseconds, SheetCount: 1));
				}
			}

			FinishBook(table, book, sw);
		} catch (Exception ex) {
			Debug.WriteLine(ex);
			table.MarkCompleted(false);
			book.UpdateStatus(new TableLoadStatus(TableLoadStage.Failed, table.RowCount, ErrorMessage: ex.Message, SheetCount: 1));
		}
	}

	private static bool IndexRemainingMapped(
		MemoryMappedByteSource mapped,
		long offset,
		StringPageTableData table,
		ColumnRegistry columns,
		LineParseScratch scratch,
		LoadedTableBook book,
		Stopwatch sw
	) {
		long fileLength = mapped.Length;
		long cursor = offset;
		long lastNotify = 0;
		int currentWindow = MappedWindowBytes;
		const int maxWindow = 512 * 1024 * 1024;

		while (cursor < fileLength && !book.Token.IsCancellationRequested) {
			int winLen = (int)Math.Min(currentWindow, fileLength - cursor);
			bool last = (cursor + winLen) >= fileLength;
			if (!mapped.TryAcquireSlice(cursor, winLen, out ReadOnlySpan<byte> span, out int stripe)) {
				return false;
			}

			int consumed;
			List<string[]> rows = new(16384);
			try {
				consumed = ParseLines(span, 0, last, columns, scratch, rows, book.Token);
			} finally {
				mapped.ReleaseSlice(stripe);
			}

			if (consumed == 0 && !last && !book.Token.IsCancellationRequested) {
				if (currentWindow < maxWindow) {
					currentWindow = Math.Min(maxWindow, currentWindow * 2);
					continue;
				}
				return false;
			}

			currentWindow = MappedWindowBytes;
			cursor += consumed;
			table.AppendColumns(columns.TakePendingNew());
			bool notify = (last && !book.Token.IsCancellationRequested) || sw.ElapsedMilliseconds - lastNotify >= UiNotifyIntervalMs;
			table.AppendRowsBatch(rows, notify);
			if (notify) {
				lastNotify = sw.ElapsedMilliseconds;
				double mbps = (cursor - offset) / (1024.0 * 1024.0) / Math.Max(0.001, sw.Elapsed.TotalSeconds);
				book.UpdateStatus(new TableLoadStatus(TableLoadStage.Indexing, table.RowCount, (double)cursor / fileLength, mbps, sw.ElapsedMilliseconds, SheetCount: 1));
			}
		}

		return true;
	}

	private static void FinishBook(StringPageTableData table, LoadedTableBook book, Stopwatch sw) {
		bool finished = !book.Token.IsCancellationRequested;
		table.MarkCompleted(finished);
		if (finished) {
			book.UpdateStatus(new TableLoadStatus(TableLoadStage.Completed, table.RowCount, 1.0, ElapsedMilliseconds: sw.ElapsedMilliseconds, SheetCount: 1, CompletedSheets: 1));
		}
	}

	/// <summary>
	/// 解析缓冲区中的完整行，返回已消费字节数（最后一个不完整行留给下一块）。
	/// </summary>
	private static int ParseLines(
		ReadOnlySpan<byte> buffer,
		int start,
		bool isFinal,
		ColumnRegistry columns,
		LineParseScratch scratch,
		List<string[]> rows,
		CancellationToken token = default
	) {
		int pos = start;
		int parsedCount = 0;
		while (pos < buffer.Length) {
			if ((parsedCount & 1023) == 0 && token.IsCancellationRequested) {
				break;
			}

			int nl = buffer[pos..].IndexOf((byte)'\n');
			int lineEnd;
			int next;
			if (nl < 0) {
				if (!isFinal) {
					break;
				}
				lineEnd = buffer.Length;
				next = buffer.Length;
			} else {
				lineEnd = pos + nl;
				next = lineEnd + 1;
			}

			ReadOnlySpan<byte> line = buffer[pos..lineEnd].Trim((byte)'\r').Trim((byte)' ');
			if (!line.IsEmpty) {
				rows.Add(ParseLine(line, columns, scratch));
				parsedCount++;
			}
			pos = next;
		}
		return pos;
	}

	private static string[] ParseLine(ReadOnlySpan<byte> line, ColumnRegistry columns, LineParseScratch scratch) {
		int cellCount = 0;
		int width = 0;
		try {
			Utf8JsonReader reader = new(line, new JsonReaderOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
			if (!reader.Read()) {
				return [];
			}
			if (reader.TokenType == JsonTokenType.StartObject) {
				while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName) {
					int idx = columns.GetOrAddProperty(ref reader);
					reader.Read();
					string val = ReadValue(ref reader, line, scratch);
					scratch.SetCell(cellCount++, idx, val);
					if (idx + 1 > width) {
						width = idx + 1;
					}
				}
			} else {
				int idx = columns.GetOrAdd(ScalarColumnName);
				scratch.SetCell(cellCount++, idx, ReadValue(ref reader, line, scratch));
				width = idx + 1;
			}
		} catch (JsonException) {
			cellCount = 0;
			int idx = columns.GetOrAdd(ScalarColumnName);
			scratch.SetCell(cellCount++, idx, Encoding.UTF8.GetString(line));
			width = idx + 1;
		}

		if (width == 0) {
			return [];
		}
		string[] row = new string[width];
		Array.Fill(row, string.Empty);
		(int Index, string Value)[] cells = scratch.Cells;
		for (int i = 0; i < cellCount; i++) {
			row[cells[i].Index] = cells[i].Value;
		}
		return row;
	}

	private static string ReadValue(ref Utf8JsonReader reader, ReadOnlySpan<byte> line, LineParseScratch scratch) {
		switch (reader.TokenType) {
			case JsonTokenType.String:
				if (!reader.ValueIsEscaped) {
					return scratch.DecodeUtf8OrPoolAscii(reader.ValueSpan);
				}
				return reader.GetString() ?? string.Empty;
			case JsonTokenType.Number:
				return scratch.DecodeNumber(reader.ValueSpan);
			case JsonTokenType.True:
				return "true";
			case JsonTokenType.False:
				return "false";
			case JsonTokenType.Null:
				return string.Empty;
			case JsonTokenType.StartObject:
			case JsonTokenType.StartArray:
				int startIdx = (int)reader.TokenStartIndex;
				reader.Skip();
				int endIdx = (int)reader.BytesConsumed;
				return Encoding.UTF8.GetString(line[startIdx..endIdx]);
			default:
				return string.Empty;
		}
	}
}
