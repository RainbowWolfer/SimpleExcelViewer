using Microsoft.Win32.SafeHandles;
using SimpleExcelViewer.Interfaces;
using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace SimpleExcelViewer.Models;

/// <summary>
/// 首屏秒开 + 后台 SIMD 多核满血追平的统一表格加载入口。
/// - 打开后几十毫秒内即返回已包含表头与首屏数据的 ITableBook 供界面立即渲染；
/// - 剩余数据在后台按块 RandomAccess 预读 + 多核 Parallel.For SIMD 解析无缝追平；
/// - 块边界由解析器自身判定（不完整尾行续接到下一块），不再依赖引号奇偶性猜测。
/// </summary>
public static class TableBookLoader {
	internal static int FirstScreenPreviewBytes = 512 * 1024;
	internal static int ChunkTargetBytes = 32 * 1024 * 1024;
	internal static int ParallelThresholdBytes = 512 * 1024;
	private const long UiNotifyIntervalMs = 65;
	private const int TailProbeBytes = 64;

	public static IReadOnlySet<string> ExcelExtensions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
		".xlsx",
		".xls",
		".xlsb",
	};

	public static IReadOnlySet<string> JsonLinesExtensions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
		".jsonl",
		".ndjson",
	};

	public static Task<ITableBook> OpenAsync(string filePath, TableOpenOptions? options = null, CancellationToken token = default) {
		options ??= TableOpenOptions.Default;
		string ext = Path.GetExtension(filePath);
		if (ExcelExtensions.Contains(ext)) {
			return ExcelBookLoader.OpenAsync(filePath, ext, options, token);
		}
		if (JsonLinesExtensions.Contains(ext)) {
			return JsonLinesBookLoader.OpenAsync(filePath, options, token);
		}
		return Task.Run(() => OpenDelimited(filePath, ext, options, token), token);
	}

	private sealed class DelimitedSession(string filePath, DelimitedFormatInfo format, bool isTranscoded, FastDelimitedTableData table) {
		public string FilePath { get; } = filePath;
		public DelimitedFormatInfo Format { get; } = format;
		public bool IsTranscoded { get; } = isTranscoded;
		public FastDelimitedTableData Table { get; } = table;
		public LoadedTableBook Book { get; set; } = null!;
		public readonly SemaphoreSlim Gate = new(1, 1);

		/// <summary>原始文件中下一个未解析行的起始偏移。</summary>
		public long NextFileOffset;
		/// <summary>最后一行在读取时没有换行结尾（可能仍在被写入），尾随追加时需要移除并重新解析。</summary>
		public bool LastRowUnterminated;
		public long LastRowFileStart;
		public byte[] TailProbe = [];
		public double AverageRowBytes = 128;
	}

	private static bool IsTranscodedEncoding(Encoding encoding) => encoding.CodePage is 1200 or 1201 or 12000 or 12001;

	private static ITableBook OpenDelimited(string filePath, string ext, TableOpenOptions options, CancellationToken externalToken) {
		using SafeFileHandle probeHandle = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
		long fileLength = RandomAccess.GetLength(probeHandle);

		int sampleLen = (int)Math.Min(fileLength, FirstScreenPreviewBytes);
		byte[] sampleBuffer = sampleLen > 0 ? GC.AllocateUninitializedArray<byte>(sampleLen) : [];
		int actualRead = sampleLen > 0 ? RandomAccess.Read(probeHandle, sampleBuffer, 0) : 0;
		if (actualRead < sampleLen) {
			Array.Resize(ref sampleBuffer, actualRead);
		}

		DelimitedFormatInfo format = TextEncodingDetector.Detect(sampleBuffer, ext, options.Encoding, options.Delimiter);
		bool isTranscoded = IsTranscodedEncoding(format.Encoding);
		Encoding parseEncoding = isTranscoded ? new UTF8Encoding(false) : format.Encoding;
		bool entireFileInSample = actualRead == fileLength;

		byte[] firstChunk;
		int payloadOffset;
		if (isTranscoded) {
			int unit = format.Encoding.CodePage is 12000 or 12001 ? 4 : 2;
			int payloadBytes = Math.Max(0, actualRead - format.BomLength);
			if (!entireFileInSample) {
				payloadBytes -= payloadBytes % unit;
			}
			string text = payloadBytes > 0 ? format.Encoding.GetString(sampleBuffer, format.BomLength, payloadBytes) : string.Empty;
			if (!entireFileInSample && text.Length > 0 && char.IsHighSurrogate(text[^1])) {
				text = text[..^1];
			}
			firstChunk = Encoding.UTF8.GetBytes(text);
			payloadOffset = 0;
		} else {
			firstChunk = sampleBuffer;
			payloadOffset = Math.Min(format.BomLength, sampleBuffer.Length);
		}

		(string[] firstRowFields, int nextRelOffset) = FastDelimitedTableData.ParseHeaderRow(
			firstChunk.AsSpan(payloadOffset),
			parseEncoding,
			(byte)format.Delimiter
		);

		string[] headers;
		int dataStart;
		if (options.HasHeaderRow) {
			headers = firstRowFields;
			dataStart = payloadOffset + nextRelOffset;
		} else {
			headers = new string[firstRowFields.Length];
			for (int i = 0; i < headers.Length; i++) {
				headers[i] = FastDelimitedTableData.DefaultColumnName(i);
			}
			dataStart = payloadOffset;
		}

		string sheetName = Path.GetFileNameWithoutExtension(filePath);
		FastDelimitedTableData table = new(sheetName, parseEncoding, format.Delimiter);
		table.SetHeader(headers, headers.Length);
		DelimitedSession session = new(filePath, format, isTranscoded, table);

		int consumed = dataStart;
		if (headers.Length > 0 && dataStart < firstChunk.Length) {
			int previewChunkId = table.RegisterChunk(firstChunk);
			FastDelimitedTableData.ParseResult preview = table.ParseChunkSlice(previewChunkId, firstChunk, dataStart, firstChunk.Length, allowIncompleteTail: !entireFileInSample);
			if (preview.MaxFieldCount > table.Stride) {
				// 首屏采样中存在比表头更宽的行：扩大页步长后重解析（成本仅 512 KB）
				table.SetHeader(headers, preview.MaxFieldCount);
				preview = table.ParseChunkSlice(previewChunkId, firstChunk, dataStart, firstChunk.Length, allowIncompleteTail: !entireFileInSample);
			}
			table.AppendPagesAndPublish(preview.Pages, notify: false);
			consumed = preview.ConsumedEnd;
			if (preview.RowCount > 0) {
				session.AverageRowBytes = Math.Max(8, (double)(preview.ConsumedEnd - dataStart) / preview.RowCount);
			}
			if (entireFileInSample) {
				RecordTailState(session, firstChunk, 0, firstChunk.Length, preview.Pages);
			}
		} else if (entireFileInSample) {
			session.NextFileOffset = fileLength;
		}

		string formatName = format.Delimiter == '\t' || ext.Equals(".tsv", StringComparison.OrdinalIgnoreCase) ? "TSV" : "CSV";
		bool finished = entireFileInSample || headers.Length == 0;

		LoadedTableBook book = new(filePath, TableFileKind.Delimited, formatName, options, [table], hasBackgroundWork: !finished, externalToken) {
			EncodingName = format.EncodingDisplayName,
			DelimiterName = format.DelimiterDisplayName,
			DetectedEncoding = format.Encoding,
			DetectedDelimiter = format.Delimiter,
		};
		session.Book = book;
		if (!isTranscoded) {
			book.TailAppendHandler = token => Task.Run(() => AppendTail(session, token), token);
		}

		if (finished) {
			if (isTranscoded) {
				session.NextFileOffset = fileLength;
			}
			table.MarkCompleted(true);
			return book;
		}

		long resumeFileOffset = isTranscoded
			? format.BomLength + format.Encoding.GetByteCount(Encoding.UTF8.GetString(firstChunk, 0, consumed))
			: consumed;

		_ = Task.Run(() => RunInitialIndexing(session, resumeFileOffset));
		return book;
	}

	private static void RunInitialIndexing(DelimitedSession session, long resumeOffset) {
		FastDelimitedTableData table = session.Table;
		LoadedTableBook book = session.Book;
		Stopwatch sw = Stopwatch.StartNew();
		session.Gate.Wait();
		try {
			long fileLength;
			using (SafeFileHandle handle = File.OpenHandle(session.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
				fileLength = RandomAccess.GetLength(handle);
			}
			book.UpdateStatus(new TableLoadStatus(TableLoadStage.Indexing, table.RowCount, fileLength > 0 ? (double)resumeOffset / fileLength : 0, SheetCount: 1));

			IndexRange(session, resumeOffset, fileLength, reportProgress: true, book.Token);

			bool finishedAll = !book.Token.IsCancellationRequested;
			table.MarkCompleted(finishedAll);
			if (finishedAll) {
				book.UpdateStatus(new TableLoadStatus(TableLoadStage.Completed, table.RowCount, 1.0, ElapsedMilliseconds: sw.ElapsedMilliseconds, SheetCount: 1, CompletedSheets: 1));
			}
		} catch (Exception ex) {
			Debug.WriteLine(ex);
			table.MarkCompleted(false);
			book.UpdateStatus(new TableLoadStatus(TableLoadStage.Failed, table.RowCount, ErrorMessage: ex.Message, SheetCount: 1));
		} finally {
			session.Gate.Release();
		}
	}

	/// <summary>
	/// 尾随模式增量追加：文件只在末尾增长时从上次位置续接解析；被截断或中间被改写时要求整体重载。
	/// </summary>
	private static TailAppendResult AppendTail(DelimitedSession session, CancellationToken token) {
		if (!session.Gate.Wait(0)) {
			return TailAppendResult.NoChange;
		}
		try {
			FastDelimitedTableData table = session.Table;
			using SafeFileHandle handle = File.OpenHandle(session.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			long length = RandomAccess.GetLength(handle);
			if (length < session.NextFileOffset) {
				return TailAppendResult.NeedsReload;
			}

			if (session.TailProbe.Length > 0) {
				byte[] probe = new byte[session.TailProbe.Length];
				int read = RandomAccess.Read(handle, probe, session.NextFileOffset - probe.Length);
				if (read != probe.Length || !probe.AsSpan().SequenceEqual(session.TailProbe)) {
					return TailAppendResult.NeedsReload;
				}
			}

			if (length == session.NextFileOffset) {
				return TailAppendResult.NoChange;
			}

			long start = session.NextFileOffset;
			if (session.LastRowUnterminated && table.RowCount > 0) {
				table.RemoveLastRow();
				start = session.LastRowFileStart;
				session.LastRowUnterminated = false;
			}

			IndexRange(session, start, length, reportProgress: false, token);
			table.MarkCompleted(true);
			session.Book.UpdateStatus(new TableLoadStatus(TableLoadStage.Completed, table.RowCount, 1.0, SheetCount: 1, CompletedSheets: 1));
			return TailAppendResult.Appended;
		} finally {
			session.Gate.Release();
		}
	}

	private static void IndexRange(DelimitedSession session, long startOffset, long endOffset, bool reportProgress, CancellationToken token) {
		FastDelimitedTableData table = session.Table;
		LoadedTableBook book = session.Book;
		Stopwatch sw = Stopwatch.StartNew();
		long lastUiNotifyMs = 0;

		using SafeFileHandle handle = File.OpenHandle(session.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);

		Decoder? decoder = session.IsTranscoded ? session.Format.Encoding.GetDecoder() : null;
		byte[]? rawBuffer = session.IsTranscoded ? GC.AllocateUninitializedArray<byte>(ChunkTargetBytes) : null;

		long cursor = startOffset;
		byte[] carry = [];

		while (cursor < endOffset) {
			if (token.IsCancellationRequested) {
				break;
			}

			byte[] chunk;
			int validLen;
			if (decoder is null) {
				int toRead = (int)Math.Min(ChunkTargetBytes, endOffset - cursor);
				chunk = GC.AllocateUninitializedArray<byte>(carry.Length + toRead);
				carry.CopyTo(chunk, 0);
				int read = RandomAccess.Read(handle, chunk.AsSpan(carry.Length, toRead), cursor);
				if (read <= 0) {
					break;
				}
				cursor += read;
				validLen = carry.Length + read;
			} else {
				int toRead = (int)Math.Min(rawBuffer!.Length, endOffset - cursor);
				int read = RandomAccess.Read(handle, rawBuffer.AsSpan(0, toRead), cursor);
				if (read <= 0) {
					break;
				}
				cursor += read;
				bool flush = cursor >= endOffset;
				int charCount = decoder.GetCharCount(rawBuffer, 0, read, flush);
				char[] chars = ArrayPool<char>.Shared.Rent(Math.Max(1, charCount));
				try {
					int decoded = decoder.GetChars(rawBuffer, 0, read, chars, 0, flush);
					int utf8Len = Encoding.UTF8.GetByteCount(chars, 0, decoded);
					chunk = GC.AllocateUninitializedArray<byte>(carry.Length + utf8Len);
					carry.CopyTo(chunk, 0);
					Encoding.UTF8.GetBytes(chars, 0, decoded, chunk, carry.Length);
					validLen = chunk.Length;
				} finally {
					ArrayPool<char>.Shared.Return(chars);
				}
			}

			bool isLastChunk = cursor >= endOffset;
			long chunkFileStart = cursor - validLen; // 仅非转码模式有意义
			int chunkId = table.RegisterChunk(chunk);
			ParallelParseResult parsed = ParseBufferMultiCore(table, chunkId, chunk, 0, validLen, allowIncompleteTail: !isLastChunk, session.AverageRowBytes);

			if (parsed.RowCount == 0) {
				table.UnregisterChunk(chunkId);
				if (!isLastChunk) {
					// 单行跨度超过整块：带着整块继续读下一块
					carry = validLen == chunk.Length ? chunk : chunk[..validLen];
					continue;
				}
				if (decoder is null) {
					session.NextFileOffset = chunkFileStart + validLen;
				}
				carry = [];
				break;
			}

			long nowMs = sw.ElapsedMilliseconds;
			bool shouldNotify = isLastChunk || (nowMs - lastUiNotifyMs >= UiNotifyIntervalMs);
			table.AppendPagesAndPublish(parsed.Pages, notify: shouldNotify);

			int remaining = validLen - parsed.ConsumedEnd;
			carry = remaining > 0 ? chunk.AsSpan(parsed.ConsumedEnd, remaining).ToArray() : [];

			if (decoder is null) {
				if (isLastChunk) {
					RecordTailState(session, chunk, chunkFileStart, validLen, parsed.Pages);
				} else {
					session.NextFileOffset = chunkFileStart + parsed.ConsumedEnd;
				}
			}

			if (reportProgress && shouldNotify) {
				long total = Math.Max(1, endOffset);
				double progress = Math.Clamp((double)cursor / total, 0, 1);
				double mbPerSec = (cursor - startOffset) / (1024.0 * 1024.0) / Math.Max(0.001, sw.Elapsed.TotalSeconds);
				book.UpdateStatus(new TableLoadStatus(TableLoadStage.Indexing, table.RowCount, progress, mbPerSec, sw.ElapsedMilliseconds, SheetCount: 1));
				lastUiNotifyMs = nowMs;
			}
		}

		if (decoder is not null) {
			session.NextFileOffset = cursor;
		}
	}

	/// <summary>
	/// 记录尾随续接所需的状态：下一次续接起点、末行是否未以换行结束、续接前的探针字节（用于检测文件被改写）。
	/// </summary>
	private static void RecordTailState(DelimitedSession session, byte[] chunk, long chunkFileStart, int validLen, List<FastDelimitedTableData.RowPage> pages) {
		session.NextFileOffset = chunkFileStart + validLen;
		session.LastRowUnterminated = false;
		if (validLen > 0 && chunk[validLen - 1] != (byte)'\n' && pages.Count > 0) {
			FastDelimitedTableData.RowPage last = pages[^1];
			if (last.Count > 0) {
				session.LastRowUnterminated = true;
				session.LastRowFileStart = chunkFileStart + last.RowStartOffsets[last.Count - 1];
			}
		}
		int probeLen = (int)Math.Min(TailProbeBytes, Math.Min(validLen, session.NextFileOffset));
		session.TailProbe = probeLen > 0 ? chunk.AsSpan(validLen - probeLen, probeLen).ToArray() : [];
	}

	internal readonly record struct ParallelParseResult(List<FastDelimitedTableData.RowPage> Pages, int ConsumedEnd, int RowCount);

	/// <summary>
	/// 将一块缓冲区按 CPU 核心数切分为行对齐的多个子区间多核并行解析。
	/// 切分点用 SIMD 引号计数做奇偶预判，再用各 worker 的解析结果严格校验：
	/// 任何中间切片以“未闭合引号”结束都说明预判失误，整体回退为单线程解析，保证结果与顺序解析完全一致。
	/// </summary>
	internal static ParallelParseResult ParseBufferMultiCore(
		FastDelimitedTableData table,
		int chunkId,
		byte[] chunk,
		int start,
		int end,
		bool allowIncompleteTail,
		double averageRowBytes
	) {
		int length = end - start;
		if (length < ParallelThresholdBytes || Environment.ProcessorCount <= 1) {
			return Sequential();
		}

		ReadOnlySpan<byte> span = chunk.AsSpan(start, length);
		bool hasAnyQuotes = span.Contains((byte)'"');
		int maxWorkers = Math.Min(Environment.ProcessorCount, Math.Max(2, length / ParallelThresholdBytes));
		List<(int SliceStart, int SliceEnd)> ranges = new(maxWorkers);

		int cur = start;
		int step = length / maxWorkers;
		int cumulativeQuotes = 0;
		int countedUpTo = start;
		for (int w = 1; w < maxWorkers; w++) {
			int target = Math.Max(cur + 1, start + (w * step));
			if (target >= end) {
				break;
			}
			int searchPos = target;
			while (searchPos < end) {
				int nlRel = chunk.AsSpan(searchPos, end - searchPos).IndexOf((byte)'\n');
				if (nlRel < 0) {
					break;
				}
				int candidate = searchPos + nlRel + 1;
				if (candidate >= end) {
					break;
				}
				if (hasAnyQuotes) {
					cumulativeQuotes += chunk.AsSpan(countedUpTo, candidate - countedUpTo).Count((byte)'"');
					countedUpTo = candidate;
					if ((cumulativeQuotes & 1) != 0) {
						searchPos = candidate;
						continue;
					}
				}
				ranges.Add((cur, candidate));
				cur = candidate;
				break;
			}
		}
		if (cur < end) {
			ranges.Add((cur, end));
		}
		if (ranges.Count <= 1) {
			return Sequential();
		}

		FastDelimitedTableData.ParseResult[] results = new FastDelimitedTableData.ParseResult[ranges.Count];
		int lastIndex = ranges.Count - 1;
		Parallel.For(0, ranges.Count, i => {
			(int s, int e) = ranges[i];
			int capacity = EstimateCapacity(e - s, averageRowBytes);
			results[i] = table.ParseChunkSlice(chunkId, chunk, s, e, allowIncompleteTail: i == lastIndex && allowIncompleteTail, capacity);
		});

		for (int i = 0; i < lastIndex; i++) {
			if (results[i].EndedInsideQuotes || results[i].ConsumedEnd != ranges[i].SliceEnd) {
				return Sequential();
			}
		}

		int totalPages = 0;
		int totalRows = 0;
		foreach (FastDelimitedTableData.ParseResult r in results) {
			totalPages += r.Pages.Count;
			totalRows += r.RowCount;
		}
		List<FastDelimitedTableData.RowPage> merged = new(totalPages);
		foreach (FastDelimitedTableData.ParseResult r in results) {
			merged.AddRange(r.Pages);
		}
		return new ParallelParseResult(merged, results[lastIndex].ConsumedEnd, totalRows);

		ParallelParseResult Sequential() {
			FastDelimitedTableData.ParseResult r = table.ParseChunkSlice(chunkId, chunk, start, end, allowIncompleteTail, EstimateCapacity(end - start, averageRowBytes));
			return new ParallelParseResult(r.Pages, r.ConsumedEnd, r.RowCount);
		}
	}

	private static int EstimateCapacity(int bytes, double averageRowBytes) {
		double estimate = bytes / Math.Max(8, averageRowBytes) * 1.1 + 64;
		return (int)Math.Clamp(estimate, 64, FastDelimitedTableData.PageSize);
	}
}
