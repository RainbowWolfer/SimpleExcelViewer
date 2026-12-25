using Microsoft.Win32.SafeHandles;
using SimpleExcelViewer.Interfaces;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace SimpleExcelViewer.Models;

/// <summary>
/// JSON Lines（.jsonl / .ndjson）加载器：每行一个 JSON 值，顶层对象的键按首次出现顺序成为列，
/// 嵌套对象 / 数组保留原始 JSON 文本；非对象行放入 "value" 列。首屏先解析 512 KB，其余后台流式追加。
/// </summary>
internal static class JsonLinesBookLoader {
	private const int ChunkBytes = 4 * 1024 * 1024;
	private const long UiNotifyIntervalMs = 65;
	private const string ScalarColumnName = "value";

	public static Task<ITableBook> OpenAsync(string filePath, TableOpenOptions options, CancellationToken externalToken) {
		return Task.Run(() => Open(filePath, options, externalToken), externalToken);
	}

	private sealed class ColumnRegistry {
		private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);
		private readonly List<string> _names = [];
		private readonly List<string> _pendingNew = [];

		public int Count => _names.Count;

		public int GetOrAdd(string name) {
			if (!_indices.TryGetValue(name, out int idx)) {
				idx = _names.Count;
				_indices[name] = idx;
				_names.Add(name);
				_pendingNew.Add(name);
			}
			return idx;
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

	private static ITableBook Open(string filePath, TableOpenOptions options, CancellationToken externalToken) {
		using SafeFileHandle handle = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
		long fileLength = RandomAccess.GetLength(handle);
		int sampleLen = (int)Math.Min(fileLength, TableBookLoader.FirstScreenPreviewBytes);
		byte[] sample = new byte[sampleLen];
		int read = sampleLen > 0 ? RandomAccess.Read(handle, sample, 0) : 0;
		int bom = read >= 3 && sample[0] == 0xEF && sample[1] == 0xBB && sample[2] == 0xBF ? 3 : 0;
		bool entire = read == fileLength;

		ColumnRegistry columns = new();
		List<string[]> rows = [];
		int consumed = ParseLines(sample.AsSpan(0, read), bom, entire, columns, rows);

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

		_ = Task.Run(() => IndexRemaining(filePath, consumed, table, columns, book));
		return book;
	}

	private static void IndexRemaining(string filePath, long offset, StringPageTableData table, ColumnRegistry columns, LoadedTableBook book) {
		Stopwatch sw = Stopwatch.StartNew();
		try {
			using SafeFileHandle handle = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
			long fileLength = RandomAccess.GetLength(handle);
			byte[] carry = [];
			long cursor = offset;
			long lastNotify = 0;

			while (cursor < fileLength && !book.Token.IsCancellationRequested) {
				int toRead = (int)Math.Min(ChunkBytes, fileLength - cursor);
				byte[] buffer = new byte[carry.Length + toRead];
				carry.CopyTo(buffer, 0);
				int n = RandomAccess.Read(handle, buffer.AsSpan(carry.Length, toRead), cursor);
				if (n <= 0) {
					break;
				}
				cursor += n;
				int valid = carry.Length + n;
				bool last = cursor >= fileLength;

				List<string[]> rows = new(4096);
				int consumed = ParseLines(buffer.AsSpan(0, valid), 0, last, columns, rows);
				carry = consumed < valid ? buffer.AsSpan(consumed, valid - consumed).ToArray() : [];

				table.AppendColumns(columns.TakePendingNew());
				bool notify = last || sw.ElapsedMilliseconds - lastNotify >= UiNotifyIntervalMs;
				table.AppendRowsBatch(rows, notify);
				if (notify) {
					lastNotify = sw.ElapsedMilliseconds;
					double mbps = (cursor - offset) / (1024.0 * 1024.0) / Math.Max(0.001, sw.Elapsed.TotalSeconds);
					book.UpdateStatus(new TableLoadStatus(TableLoadStage.Indexing, table.RowCount, (double)cursor / fileLength, mbps, sw.ElapsedMilliseconds, SheetCount: 1));
				}
			}

			bool finished = !book.Token.IsCancellationRequested;
			table.MarkCompleted(finished);
			if (finished) {
				book.UpdateStatus(new TableLoadStatus(TableLoadStage.Completed, table.RowCount, 1.0, ElapsedMilliseconds: sw.ElapsedMilliseconds, SheetCount: 1, CompletedSheets: 1));
			}
		} catch (Exception ex) {
			Debug.WriteLine(ex);
			table.MarkCompleted(false);
			book.UpdateStatus(new TableLoadStatus(TableLoadStage.Failed, table.RowCount, ErrorMessage: ex.Message, SheetCount: 1));
		}
	}

	/// <summary>
	/// 解析缓冲区中的完整行，返回已消费字节数（最后一个不完整行留给下一块）。
	/// </summary>
	private static int ParseLines(ReadOnlySpan<byte> buffer, int start, bool isFinal, ColumnRegistry columns, List<string[]> rows) {
		int pos = start;
		while (pos < buffer.Length) {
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
				rows.Add(ParseLine(line, columns));
			}
			pos = next;
		}
		return pos;
	}

	private static string[] ParseLine(ReadOnlySpan<byte> line, ColumnRegistry columns) {
		List<(int Index, string Value)> cells = new(16);
		try {
			Utf8JsonReader reader = new(line, new JsonReaderOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
			if (!reader.Read()) {
				return [];
			}
			if (reader.TokenType == JsonTokenType.StartObject) {
				while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName) {
					string name = reader.GetString() ?? string.Empty;
					int idx = columns.GetOrAdd(name);
					reader.Read();
					cells.Add((idx, ReadValue(ref reader, line)));
				}
			} else {
				cells.Add((columns.GetOrAdd(ScalarColumnName), ReadValue(ref reader, line)));
			}
		} catch (JsonException) {
			cells.Clear();
			cells.Add((columns.GetOrAdd(ScalarColumnName), Encoding.UTF8.GetString(line)));
		}

		int width = 0;
		foreach ((int index, _) in cells) {
			width = Math.Max(width, index + 1);
		}
		string[] row = new string[width];
		Array.Fill(row, string.Empty);
		foreach ((int index, string value) in cells) {
			row[index] = value;
		}
		return row;
	}

	private static string ReadValue(ref Utf8JsonReader reader, ReadOnlySpan<byte> line) {
		switch (reader.TokenType) {
			case JsonTokenType.String:
				return reader.GetString() ?? string.Empty;
			case JsonTokenType.Number:
				return Encoding.UTF8.GetString(reader.ValueSpan);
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
