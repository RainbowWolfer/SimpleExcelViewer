using ExcelDataReader;
using Microsoft.Win32.SafeHandles;
using SimpleExcelViewer.Interfaces;
using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace SimpleExcelViewer.Models;

public sealed class LoadedTableBook : ITableBook {
	private readonly CancellationTokenSource _cts = new();
	private readonly Action<int>? _prioritizeSheetCallback;
	private volatile bool _isBackgroundLoading;
	private volatile bool _isInterrupted;
	private double? _backgroundProgress;
	private string _backgroundStatus = string.Empty;

	public string FilePath { get; }
	public string FormatDescription { get; }
	public string EncodingDescription { get; }
	public string DelimiterDescription { get; }
	public IReadOnlyList<ITableData> Sheets { get; }

	public bool IsBackgroundLoading => _isBackgroundLoading;
	public bool IsInterrupted => _isInterrupted;
	public double? BackgroundProgress => _backgroundProgress;
	public string BackgroundStatus => _backgroundStatus;

	public CancellationToken Token => _cts.Token;

	public event Action? StatusChanged;

	public LoadedTableBook(
		string filePath,
		string formatDescription,
		string encodingDescription,
		string delimiterDescription,
		IReadOnlyList<ITableData> sheets,
		bool hasBackgroundWork,
		Action<int>? prioritizeSheetCallback = null
	) {
		FilePath = filePath;
		FormatDescription = formatDescription;
		EncodingDescription = encodingDescription;
		DelimiterDescription = delimiterDescription;
		Sheets = sheets;
		_isBackgroundLoading = hasBackgroundWork;
		_prioritizeSheetCallback = prioritizeSheetCallback;
	}

	internal void UpdateBackgroundStatus(bool isLoading, double? progress, string status) {
		_isBackgroundLoading = isLoading;
		_backgroundProgress = progress;
		_backgroundStatus = status;
		StatusChanged?.Invoke();
	}

	public void InterruptLoading() {
		if (!_isBackgroundLoading) {
			return;
		}
		_isInterrupted = true;
		try {
			_cts.Cancel();
		} catch (ObjectDisposedException) {
		}
		UpdateBackgroundStatus(false, null, "Interrupted (showing partial data)");
	}

	public void PrioritizeSheet(int sheetIndex) {
		_prioritizeSheetCallback?.Invoke(sheetIndex);
	}

	public void Dispose() {
		try {
			_cts.Cancel();
		} catch (ObjectDisposedException) {
		}
		_cts.Dispose();
		foreach (ITableData sheet in Sheets) {
			sheet.Dispose();
		}
	}
}

/// <summary>
/// 首屏秒开 + 后台 SIMD 多核满血追平的统一表格加载器。
/// - 打开后几十毫秒内即返回已包含表头与首屏前几百行的 ITableBook 供界面立即渲染；
/// - 剩余全量数据在后台采用 RandomAccess 多块连续预读 + 多核 Parallel.For SIMD 扫描无缝追平。
/// </summary>
public static class TableBookLoader {
	private const int FirstScreenPreviewBytes = 512 * 1024; // 512 KB 首屏瞬时采样区
	private const int FirstScreenTargetRows = 300;
	private const int ChunkTargetBytes = 32 * 1024 * 1024; // 32 MB 物理内存块

	private static readonly HashSet<string> ExcelExtensions = new(StringComparer.OrdinalIgnoreCase) {
		".xlsx",
		".xls",
		".xlsb",
	};

	public static Task<ITableBook> OpenInstantAsync(string filePath, CancellationToken externalToken = default) {
		string ext = Path.GetExtension(filePath);
		if (ExcelExtensions.Contains(ext)) {
			return OpenExcelInstantAsync(filePath, ext, externalToken);
		}
		return Task.Run(() => OpenDelimitedInstant(filePath, ext, externalToken), externalToken);
	}

	private static ITableBook OpenDelimitedInstant(string filePath, string ext, CancellationToken externalToken) {
		using SafeFileHandle probeHandle = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, FileOptions.SequentialScan);
		long fileLength = RandomAccess.GetLength(probeHandle);

		int sampleLen = (int)Math.Min(fileLength, FirstScreenPreviewBytes);
		byte[] sampleBuffer = sampleLen > 0 ? GC.AllocateUninitializedArray<byte>(sampleLen) : [];
		int actualRead = sampleLen > 0 ? RandomAccess.Read(probeHandle, sampleBuffer, 0) : 0;
		if (actualRead < sampleLen) {
			Array.Resize(ref sampleBuffer, actualRead);
		}

		DelimitedFormatInfo format = TextEncodingDetector.Detect(sampleBuffer, ext);
		bool isUtf16 = format.Encoding.CodePage is 1200 or 1201 or 12000 or 12001;
		Encoding parseEncoding = isUtf16 ? new UTF8Encoding(false) : format.Encoding;

		byte[] firstChunk;
		int payloadOffset;
		bool entireFileInSample = actualRead == fileLength;

		if (isUtf16) {
			int payloadBytes = Math.Max(0, actualRead - format.BomLength);
			if (!entireFileInSample) {
				payloadBytes &= ~1;
			}
			string text = payloadBytes > 0 ? format.Encoding.GetString(sampleBuffer, format.BomLength, payloadBytes) : string.Empty;
			firstChunk = Encoding.UTF8.GetBytes(text);
			payloadOffset = 0;
		} else {
			firstChunk = sampleBuffer;
			payloadOffset = format.BomLength;
		}

		// 若尚未读完全部文件，首屏缓冲区裁到最后一个安全换行符，避免把半截行画上首屏
		int safeSliceEnd = firstChunk.Length;
		if (!entireFileInSample && safeSliceEnd > payloadOffset) {
			int lastNl = FindLastCompleteLineEnd(firstChunk.AsSpan(payloadOffset, safeSliceEnd - payloadOffset));
			if (lastNl > 0) {
				safeSliceEnd = payloadOffset + lastNl;
			}
		}

		(string[] headers, int nextRelOffset) = FastDelimitedTableData.ParseHeaderRow(
			firstChunk.AsSpan(payloadOffset, Math.Max(0, safeSliceEnd - payloadOffset)),
			parseEncoding,
			(byte)format.Delimiter
		);

		int dataStartInFirstChunk = payloadOffset + nextRelOffset;
		string sheetName = Path.GetFileNameWithoutExtension(filePath);
		FastDelimitedTableData table = new(sheetName, parseEncoding, format.Delimiter);
		table.SetHeader(headers);

		if (headers.Length > 0 && dataStartInFirstChunk < safeSliceEnd) {
			int previewChunkId = table.RegisterChunk(firstChunk);
			List<FastDelimitedTableData.RowPage> firstPages = table.ParseChunkSlice(
				previewChunkId,
				firstChunk,
				dataStartInFirstChunk,
				safeSliceEnd
			);
			table.AppendPagesAndPublish(firstPages, notify: false);
		}

		string formatDesc = ext.Equals(".tsv", StringComparison.OrdinalIgnoreCase) ? "TSV" : "CSV";
		if (entireFileInSample || headers.Length == 0) {
			table.MarkCompleted(true);
			return new LoadedTableBook(
				filePath,
				formatDesc,
				format.EncodingDisplayName,
				format.DelimiterDisplayName,
				[table],
				hasBackgroundWork: false
			);
		}

		// 启动后台多核 SIMD 满血追平任务（如果是 UTF-8/GB18030，直接从首屏已完成的字节偏移无缝续接！）
		LoadedTableBook book = new(
			filePath,
			formatDesc,
			format.EncodingDisplayName,
			format.DelimiterDisplayName,
			[table],
			hasBackgroundWork: true
		);

		long resumeFileOffset = isUtf16 ? format.BomLength : safeSliceEnd;
		bool replacePreviewOnResume = isUtf16;

		_ = Task.Run(() => RunFullDelimitedIndexing(
			filePath,
			format,
			isUtf16,
			resumeFileOffset,
			replacePreviewOnResume,
			table,
			book,
			externalToken
		));

		return book;
	}

	private static void RunFullDelimitedIndexing(
		string filePath,
		DelimitedFormatInfo format,
		bool isUtf16,
		long resumeOffset,
		bool replacePreview,
		FastDelimitedTableData table,
		LoadedTableBook book,
		CancellationToken externalToken
	) {
		Stopwatch sw = Stopwatch.StartNew();
		try {
			using SafeFileHandle handle = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, FileOptions.SequentialScan);
			long fileLength = RandomAccess.GetLength(handle);

			if (isUtf16) {
				// UTF-16 文件整块转码为 UTF-8 后一次性多核切分
				using FileStream fs = new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.SequentialScan);
				using StreamReader sr = new(fs, format.Encoding, detectEncodingFromByteOrderMarks: true);
				string allText = sr.ReadToEnd();
				if (book.Token.IsCancellationRequested || externalToken.IsCancellationRequested) {
					table.MarkCompleted(false);
					return;
				}
				byte[] utf8Bytes = Encoding.UTF8.GetBytes(allText);
				(_, int dataOffset) = FastDelimitedTableData.ParseHeaderRow(utf8Bytes, Encoding.UTF8, (byte)format.Delimiter);
				int chunkId = table.RegisterChunk(utf8Bytes);
				List<FastDelimitedTableData.RowPage> pages = ParseBufferMultiCore(table, chunkId, utf8Bytes, dataOffset, utf8Bytes.Length);
				int totalRows = 0;
				foreach (FastDelimitedTableData.RowPage p in pages) {
					totalRows += p.Count;
				}
				table.ReplacePagesAndPublish(pages, totalRows, notify: true);
				table.MarkCompleted(true);
				book.UpdateBackgroundStatus(false, 1.0, $"Loaded {table.RowCount:N0} rows in {sw.ElapsedMilliseconds} ms");
				return;
			}

			long cursor = resumeOffset;
			byte[] carryOver = [];
			long lastUiNotifyMs = sw.ElapsedMilliseconds;
			bool firstBatchReplaced = !replacePreview;

			while (cursor < fileLength) {
				if (book.Token.IsCancellationRequested || externalToken.IsCancellationRequested) {
					break;
				}

				int toRead = (int)Math.Min(ChunkTargetBytes, fileLength - cursor);
				int totalBufSize = carryOver.Length + toRead;
				byte[] chunk = GC.AllocateUninitializedArray<byte>(totalBufSize);
				if (carryOver.Length > 0) {
					Buffer.BlockCopy(carryOver, 0, chunk, 0, carryOver.Length);
				}

				int readBytes = RandomAccess.Read(handle, chunk.AsSpan(carryOver.Length, toRead), cursor);
				cursor += readBytes;
				int validLen = carryOver.Length + readBytes;
				bool isLastChunk = cursor >= fileLength || readBytes == 0;

				int parseEnd = validLen;
				if (!isLastChunk) {
					int safeEnd = FindSafeChunkSplitPoint(chunk.AsSpan(0, validLen));
					if (safeEnd <= 0) {
						// 极端情况：单行跨度超过 32MB，扩充 carryOver 继续读下一块
						carryOver = validLen == chunk.Length ? chunk : chunk[..validLen];
						continue;
					}
					parseEnd = safeEnd;
					int remLen = validLen - parseEnd;
					carryOver = remLen > 0 ? chunk.AsSpan(parseEnd, remLen).ToArray() : [];
				} else {
					carryOver = [];
				}

				int chunkId = table.RegisterChunk(chunk);
				List<FastDelimitedTableData.RowPage> pages = ParseBufferMultiCore(table, chunkId, chunk, 0, parseEnd);

				long nowMs = sw.ElapsedMilliseconds;
				bool shouldNotifyUi = isLastChunk || (nowMs - lastUiNotifyMs >= 65);

				if (!firstBatchReplaced) {
					int rows = 0;
					foreach (FastDelimitedTableData.RowPage p in pages) {
						rows += p.Count;
					}
					table.ReplacePagesAndPublish(pages, rows, notify: shouldNotifyUi);
					firstBatchReplaced = true;
				} else {
					table.AppendPagesAndPublish(pages, notify: shouldNotifyUi);
				}

				if (shouldNotifyUi) {
					double progress = fileLength > 0 ? (double)cursor / fileLength : 1.0;
					double mbPerSec = (cursor / (1024.0 * 1024.0)) / Math.Max(0.001, nowMs / 1000.0);
					book.UpdateBackgroundStatus(
						isLoading: !isLastChunk,
						progress: progress,
						status: $"Indexing {table.RowCount:N0} rows ({progress:P0}, {mbPerSec:0} MB/s)"
					);
					lastUiNotifyMs = nowMs;
				}
			}

			if (carryOver.Length > 0 && !book.Token.IsCancellationRequested && !externalToken.IsCancellationRequested) {
				int chunkId = table.RegisterChunk(carryOver);
				List<FastDelimitedTableData.RowPage> tailPages = table.ParseChunkSlice(chunkId, carryOver, 0, carryOver.Length);
				table.AppendPagesAndPublish(tailPages, notify: true);
			}

			bool finishedAll = !book.Token.IsCancellationRequested && !externalToken.IsCancellationRequested;
			table.MarkCompleted(finishedAll);
			if (finishedAll) {
				book.UpdateBackgroundStatus(false, 1.0, $"Loaded {table.RowCount:N0} rows in {sw.ElapsedMilliseconds} ms");
			}
		} catch (Exception ex) {
			Debug.WriteLine(ex);
			table.MarkCompleted(false);
			book.UpdateBackgroundStatus(false, null, $"Background indexing error: {ex.Message}");
		}
	}

	/// <summary>
	/// 将一块 32MB 字节缓冲区按 CPU 核心数切分为行对齐且不在双引号内的多个子区间，多核 Parallel.For 同步满血解析！
	/// </summary>
	private static List<FastDelimitedTableData.RowPage> ParseBufferMultiCore(
		FastDelimitedTableData table,
		int chunkId,
		byte[] chunk,
		int start,
		int end
	) {
		int length = end - start;
		if (length < 512 * 1024 || Environment.ProcessorCount <= 1) {
			return table.ParseChunkSlice(chunkId, chunk, start, end);
		}

		ReadOnlySpan<byte> span = chunk.AsSpan(start, length);
		bool hasAnyQuotes = span.Contains((byte)'"');

		int maxWorkers = Math.Min(Environment.ProcessorCount, Math.Max(2, length / (512 * 1024)));
		List<(int SliceStart, int SliceEnd)> ranges = new(maxWorkers);

		if (!hasAnyQuotes) {
			// 无双引号快路径（90% 的纯日志/数值 CSV）：任意 \n 都是 100% 安全的并行切分点！
			int cur = start;
			int step = length / maxWorkers;
			for (int w = 1; w < maxWorkers; w++) {
				int target = start + (w * step);
				if (target <= cur || target >= end) {
					continue;
				}
				int nlRel = chunk.AsSpan(target, end - target).IndexOf((byte)'\n');
				if (nlRel >= 0) {
					int splitAt = target + nlRel + 1;
					if (splitAt > cur && splitAt < end) {
						ranges.Add((cur, splitAt));
						cur = splitAt;
					}
				}
			}
			if (cur < end) {
				ranges.Add((cur, end));
			}
		} else {
			// 含双引号：利用 SIMD MemoryExtensions.Count 极速统计累计双引号奇偶性，仅在偶数引号的 \n 处安全切分！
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
					int candidateSplit = searchPos + nlRel + 1;
					cumulativeQuotes += MemoryExtensions.Count(chunk.AsSpan(countedUpTo, candidateSplit - countedUpTo), (byte)'"');
					countedUpTo = candidateSplit;

					if ((cumulativeQuotes & 1) == 0) {
						ranges.Add((cur, candidateSplit));
						cur = candidateSplit;
						break;
					}
					searchPos = candidateSplit;
				}
			}
			if (cur < end) {
				ranges.Add((cur, end));
			}
		}

		if (ranges.Count <= 1) {
			return table.ParseChunkSlice(chunkId, chunk, start, end);
		}

		List<FastDelimitedTableData.RowPage>[] workerResults = new List<FastDelimitedTableData.RowPage>[ranges.Count];
		Parallel.For(0, ranges.Count, i => {
			(int s, int e) = ranges[i];
			workerResults[i] = table.ParseChunkSlice(chunkId, chunk, s, e);
		});

		int totalPages = 0;
		for (int i = 0; i < workerResults.Length; i++) {
			totalPages += workerResults[i].Count;
		}

		List<FastDelimitedTableData.RowPage> merged = new(totalPages);
		for (int i = 0; i < workerResults.Length; i++) {
			merged.AddRange(workerResults[i]);
		}
		return merged;
	}

	private static int FindLastCompleteLineEnd(ReadOnlySpan<byte> span) {
		if (!span.Contains((byte)'"')) {
			int lastNl = span.LastIndexOf((byte)'\n');
			return lastNl >= 0 ? lastNl + 1 : 0;
		}

		// 从末尾往前找第一个使前缀引号总数为偶数的 \n
		int totalQuotes = MemoryExtensions.Count(span, (byte)'"');
		int pos = span.Length;
		int quotesBeforePos = totalQuotes;

		while (pos > 0) {
			int nl = span[..pos].LastIndexOf((byte)'\n');
			if (nl < 0) {
				return 0;
			}
			int splitEnd = nl + 1;
			quotesBeforePos -= MemoryExtensions.Count(span[splitEnd..pos], (byte)'"');
			if ((quotesBeforePos & 1) == 0) {
				return splitEnd;
			}
			pos = nl;
		}
		return 0;
	}

	private static int FindSafeChunkSplitPoint(ReadOnlySpan<byte> span) => FindLastCompleteLineEnd(span);

	private static async Task<ITableBook> OpenExcelInstantAsync(string filePath, string ext, CancellationToken externalToken) {
		TaskCompletionSource<ITableBook> firstPaintTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

		_ = Task.Run(() => {
			Stopwatch sw = Stopwatch.StartNew();
			LoadedTableBook? book = null;
			List<StringPageTableData> sheets = [];
			int requestedPrioritySheet = -1;

			try {
				// 第 1 趟（毫秒级）：枚举所有工作表名称
				List<string> sheetNames = [];
				using (FileStream metaStream = new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 32768, FileOptions.SequentialScan))
				using (IExcelDataReader metaReader = ExcelReaderFactory.CreateReader(metaStream)) {
					do {
						string name = string.IsNullOrWhiteSpace(metaReader.Name) ? $"Sheet{sheetNames.Count + 1}" : metaReader.Name;
						sheetNames.Add(name);
					} while (metaReader.NextResult());
				}

				if (sheetNames.Count == 0) {
					sheetNames.Add("Sheet1");
				}

				foreach (string name in sheetNames) {
					sheets.Add(new StringPageTableData(name));
				}

				string formatDesc = ext.ToUpperInvariant().TrimStart('.');
				book = new LoadedTableBook(
					filePath,
					formatDesc,
					"Binary / OpenXML",
					$"{sheets.Count} Sheet(s)",
					sheets,
					hasBackgroundWork: true,
					prioritizeSheetCallback: idx => Volatile.Write(ref requestedPrioritySheet, idx)
				);

				// 第 2 趟：流式读取第 1 个 Sheet，满 300 行立即触发 First-Paint 把界面推上屏幕！
				bool[] loadedFlags = new bool[sheets.Count];
				using (FileStream stream = new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.SequentialScan))
				using (IExcelDataReader reader = ExcelReaderFactory.CreateReader(stream)) {
					int currentIdx = 0;
					do {
						if (book.Token.IsCancellationRequested || externalToken.IsCancellationRequested) {
							break;
						}

						// 检查用户是否点击抢占了尚未加载的后面某个 Sheet
						int prio = Volatile.Read(ref requestedPrioritySheet);
						if (prio > currentIdx && prio < sheets.Count && !loadedFlags[prio]) {
							LoadSpecificExcelSheet(filePath, prio, sheets[prio], book, externalToken);
							loadedFlags[prio] = true;
						}

						if (!loadedFlags[currentIdx]) {
							int capturedIdx = currentIdx;
							ExcelSheetStreamReader.ReadSheetRows(
								reader,
								sheets[capturedIdx],
								maxFirstPaintRows: FirstScreenTargetRows,
								onFirstPaintReady: () => {
									if (capturedIdx == 0) {
										firstPaintTcs.TrySetResult(book);
									}
								},
								onProgressTick: rows => {
									book.UpdateBackgroundStatus(
										isLoading: true,
										progress: null,
										status: $"Loading [{sheets[capturedIdx].SheetName}]: {rows:N0} rows..."
									);
								},
								token: book.Token
							);
							loadedFlags[capturedIdx] = true;
						}

						currentIdx++;
					} while (currentIdx < sheets.Count && reader.NextResult());
				}

				foreach (StringPageTableData s in sheets) {
					if (s.IsLoading) {
						s.MarkCompleted(!book.Token.IsCancellationRequested);
					}
				}

				if (!book.Token.IsCancellationRequested && !externalToken.IsCancellationRequested) {
					int totalRowsAll = 0;
					foreach (StringPageTableData s in sheets) {
						totalRowsAll += s.RowCount;
					}
					book.UpdateBackgroundStatus(false, 1.0, $"Loaded {sheets.Count} sheet(s), {totalRowsAll:N0} rows in {sw.ElapsedMilliseconds} ms");
				}
				firstPaintTcs.TrySetResult(book);
			} catch (Exception ex) {
				foreach (StringPageTableData s in sheets) {
					s.Dispose();
				}
				if (!firstPaintTcs.TrySetException(ex)) {
					book?.UpdateBackgroundStatus(false, null, $"Excel load error: {ex.Message}");
				}
			}
		}, externalToken);

		return await firstPaintTcs.Task;
	}

	private static void LoadSpecificExcelSheet(
		string filePath,
		int targetSheetIndex,
		StringPageTableData targetSheet,
		LoadedTableBook book,
		CancellationToken externalToken
	) {
		using FileStream stream = new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.SequentialScan);
		using IExcelDataReader reader = ExcelReaderFactory.CreateReader(stream);
		int idx = 0;
		while (idx < targetSheetIndex && reader.NextResult()) {
			idx++;
		}
		if (idx == targetSheetIndex) {
			ExcelSheetStreamReader.ReadSheetRows(
				reader,
				targetSheet,
				maxFirstPaintRows: FirstScreenTargetRows,
				onFirstPaintReady: null,
				onProgressTick: rows => book.UpdateBackgroundStatus(true, null, $"Loading [{targetSheet.SheetName}]: {rows:N0} rows..."),
				token: book.Token
			);
		}
	}
}