using ExcelDataReader;
using ExcelNumberFormat;
using SimpleExcelViewer.Interfaces;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace SimpleExcelViewer.Models;

/// <summary>
/// Excel (.xlsx / .xls / .xlsb) 首屏秒开加载器：
/// - 工作簿只打开一次：同一个 reader 先枚举 Sheet 名再 Reset 读取第 1 个 Sheet，首屏不再重复解析 sharedStrings；
/// - 第 1 个 Sheet 满 300 行立即上屏，随后其余 Sheet 由多个独立 reader 并行读取；
/// - 用户点击尚未开始的 Sheet 时立即为它单开 reader 抢占加载，无需等待前面的 Sheet 读完。
/// </summary>
internal static class ExcelBookLoader {
	internal static int FirstScreenTargetRows = 300;
	private const long UiNotifyIntervalMs = 60;
	private static readonly string[] EmptyRow = [];

	public static Task<ITableBook> OpenAsync(string filePath, string ext, TableOpenOptions options, CancellationToken externalToken) {
		TaskCompletionSource<ITableBook> firstPaintTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
		CancellationTokenRegistration registration = externalToken.Register(() => firstPaintTcs.TrySetCanceled(externalToken));
		_ = firstPaintTcs.Task.ContinueWith(_ => registration.Dispose(), TaskScheduler.Default);
		_ = Task.Run(() => Run(filePath, ext, options, firstPaintTcs, externalToken));
		return firstPaintTcs.Task;
	}

	private sealed class SheetScheduler(int count) {
		private readonly int[] _started = new int[count];
		private int _priority = -1;

		public bool TryStart(int index) => (uint)index < (uint)_started.Length && Interlocked.Exchange(ref _started[index], 1) == 0;

		public void SetPriority(int index) => Volatile.Write(ref _priority, index);

		public int TakeNext() {
			int prio = Interlocked.Exchange(ref _priority, -1);
			if (prio >= 0 && TryStart(prio)) {
				return prio;
			}
			for (int i = 0; i < _started.Length; i++) {
				if (TryStart(i)) {
					return i;
				}
			}
			return -1;
		}
	}

	private static void Run(string filePath, string ext, TableOpenOptions options, TaskCompletionSource<ITableBook> firstPaintTcs, CancellationToken externalToken) {
		Stopwatch sw = Stopwatch.StartNew();
		List<StringPageTableData> sheets = [];
		LoadedTableBook? book = null;
		int completedSheets = 0;
		string? lastError = null;

		try {
			if (externalToken.IsCancellationRequested) {
				firstPaintTcs.TrySetCanceled(externalToken);
				return;
			}

			using FileStream stream = OpenStream(filePath);
			using IExcelDataReader reader = ExcelReaderFactory.CreateReader(stream);

			List<string> sheetNames = [];
			do {
				sheetNames.Add(string.IsNullOrWhiteSpace(reader.Name) ? $"Sheet{sheetNames.Count + 1}" : reader.Name);
			} while (reader.NextResult());
			reader.Reset();

			foreach (string name in sheetNames) {
				sheets.Add(new StringPageTableData(name));
			}

			SheetScheduler scheduler = new(sheets.Count);
			LoadedTableBook createdBook = null!;
			createdBook = new LoadedTableBook(
				filePath,
				TableFileKind.Excel,
				ext.ToUpperInvariant().TrimStart('.'),
				options,
				sheets,
				hasBackgroundWork: true,
				externalToken,
				prioritizeSheetCallback: idx => {
					scheduler.SetPriority(idx);
					if (scheduler.TryStart(idx)) {
						_ = Task.Run(() => LoadSheetWithOwnReader(idx));
					}
				}
			) {
				EncodingName = "OpenXML / BIFF",
			};
			book = createdBook;
			book.UpdateStatus(new TableLoadStatus(TableLoadStage.LoadingSheets, SheetCount: sheets.Count));

			bool backgroundStarted = false;
			void StartBackgroundSheets() {
				if (backgroundStarted || sheets.Count <= 1) {
					return;
				}
				backgroundStarted = true;
				int workers = Math.Clamp(Environment.ProcessorCount / 2, 1, sheets.Count - 1);
				for (int w = 0; w < workers; w++) {
					_ = Task.Run(() => {
						int idx;
						while (!createdBook.Token.IsCancellationRequested && (idx = scheduler.TakeNext()) >= 0) {
							LoadSheetWithOwnReader(idx);
						}
					});
				}
			}

			void ReportProgress() {
				long rows = 0;
				foreach (StringPageTableData s in sheets) {
					rows += s.RowCount;
				}
				createdBook.UpdateStatus(new TableLoadStatus(TableLoadStage.LoadingSheets, rows, ElapsedMilliseconds: sw.ElapsedMilliseconds, SheetCount: sheets.Count, CompletedSheets: Volatile.Read(ref completedSheets)));
			}

			void OnSheetFinished() {
				int done = Interlocked.Increment(ref completedSheets);
				if (done < sheets.Count) {
					ReportProgress();
					return;
				}
				long rows = 0;
				foreach (StringPageTableData s in sheets) {
					rows += s.RowCount;
				}
				if (createdBook.Token.IsCancellationRequested) {
					return;
				}
				createdBook.UpdateStatus(lastError is null
					? new TableLoadStatus(TableLoadStage.Completed, rows, 1.0, ElapsedMilliseconds: sw.ElapsedMilliseconds, SheetCount: sheets.Count, CompletedSheets: sheets.Count)
					: new TableLoadStatus(TableLoadStage.Failed, rows, ErrorMessage: lastError, SheetCount: sheets.Count, CompletedSheets: sheets.Count));
			}

			void LoadSheetWithOwnReader(int idx) {
				try {
					using FileStream s = OpenStream(filePath);
					using IExcelDataReader r = ExcelReaderFactory.CreateReader(s);
					int i = 0;
					while (i < idx && r.NextResult()) {
						i++;
					}
					if (i == idx) {
						ReadSheet(r, sheets[idx], options, onFirstPaint: null, ReportProgress, createdBook.Token);
					} else {
						sheets[idx].MarkCompleted(false);
					}
				} catch (Exception ex) {
					Debug.WriteLine(ex);
					lastError = ex.Message;
					sheets[idx].MarkCompleted(false);
				} finally {
					OnSheetFinished();
				}
			}

			scheduler.TryStart(0);
			try {
				ReadSheet(reader, sheets[0], options, onFirstPaint: () => {
					firstPaintTcs.TrySetResult(createdBook);
					StartBackgroundSheets();
				}, ReportProgress, book.Token);
			} catch (Exception ex) when (firstPaintTcs.Task.IsCompleted) {
				// 首屏已上屏后才出错：保留已读数据并在状态栏提示
				Debug.WriteLine(ex);
				lastError = ex.Message;
				sheets[0].MarkCompleted(false);
			}
			firstPaintTcs.TrySetResult(createdBook);
			StartBackgroundSheets();
			OnSheetFinished();
		} catch (Exception ex) {
			Debug.WriteLine(ex);
			if (!firstPaintTcs.TrySetException(ex)) {
				lastError = ex.Message;
				book?.UpdateStatus(new TableLoadStatus(TableLoadStage.Failed, ErrorMessage: ex.Message, SheetCount: sheets.Count));
			} else {
				foreach (StringPageTableData s in sheets) {
					s.Dispose();
				}
			}
		}
	}

	private static FileStream OpenStream(string filePath) {
		return new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);
	}

	private static void ReadSheet(
		IExcelDataReader reader,
		StringPageTableData targetSheet,
		TableOpenOptions options,
		Action? onFirstPaint,
		Action? onProgressTick,
		CancellationToken token
	) {
		ExcelValueFormatter formatter = new();
		int colCount = reader.FieldCount;
		if (colCount <= 0 || !reader.Read()) {
			targetSheet.InitializeColumns([]);
			targetSheet.MarkCompleted(true);
			onFirstPaint?.Invoke();
			return;
		}

		string[] firstRow = formatter.ReadRow(reader, colCount);
		List<string[]> batch = new(Math.Max(256, FirstScreenTargetRows));
		string[] headers = new string[colCount];
		if (options.HasHeaderRow) {
			for (int c = 0; c < colCount; c++) {
				string h = firstRow[c].Trim();
				headers[c] = string.IsNullOrEmpty(h) ? FastDelimitedTableData.DefaultColumnName(c) : h;
			}
		} else {
			for (int c = 0; c < colCount; c++) {
				headers[c] = FastDelimitedTableData.DefaultColumnName(c);
			}
			batch.Add(firstRow);
		}
		targetSheet.InitializeColumns(headers);

		bool firstPaintFired = false;
		long lastTick = Environment.TickCount64;
		int pendingEmptyRows = 0;

		while (!token.IsCancellationRequested && reader.Read()) {
			string[] row = formatter.ReadRow(reader, colCount);
			if (IsEmptyRow(row)) {
				// 暂存空行：仅当后面还有非空行时才补回（保持 Excel 行号对齐），末尾的格式化空行直接丢弃
				pendingEmptyRows++;
				continue;
			}
			for (; pendingEmptyRows > 0; pendingEmptyRows--) {
				batch.Add(EmptyRow);
			}
			batch.Add(row);

			if (!firstPaintFired && batch.Count >= FirstScreenTargetRows) {
				targetSheet.AppendRowsBatch(batch, notify: false);
				batch = new List<string[]>(4096);
				firstPaintFired = true;
				onFirstPaint?.Invoke();
				lastTick = Environment.TickCount64;
				continue;
			}

			if (batch.Count >= 4096) {
				long now = Environment.TickCount64;
				bool shouldNotify = now - lastTick >= UiNotifyIntervalMs;
				targetSheet.AppendRowsBatch(batch, notify: shouldNotify);
				batch.Clear();
				if (shouldNotify) {
					onProgressTick?.Invoke();
					lastTick = now;
				}
			}
		}

		if (batch.Count > 0) {
			targetSheet.AppendRowsBatch(batch, notify: firstPaintFired);
		}
		if (!firstPaintFired) {
			onFirstPaint?.Invoke();
		}
		targetSheet.MarkCompleted(!token.IsCancellationRequested);
	}

	private static bool IsEmptyRow(string[] row) {
		foreach (string cell in row) {
			if (cell.Length > 0) {
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// 按单元格数字格式还原 Excel 显示文本（千分位、百分比、货币、日期），并对短字符串做局部去重池化。
	/// </summary>
	private sealed class ExcelValueFormatter {
		private readonly Dictionary<string, string> _pool = new(4096, StringComparer.Ordinal);
		private readonly Dictionary<string, NumberFormat?> _formats = new(StringComparer.Ordinal);

		public string[] ReadRow(IExcelDataReader reader, int colCount) {
			string[] row = new string[colCount];
			for (int c = 0; c < colCount; c++) {
				row[c] = Format(reader, c);
			}
			return row;
		}

		private string Format(IExcelDataReader reader, int col) {
			object? val = reader.GetValue(col);
			if (val is null) {
				return string.Empty;
			}

			string str = val switch {
				string s => s,
				double d => FormatNumeric(reader, col, d),
				DateTime dt => FormatDate(reader, col, dt),
				bool b => b ? "TRUE" : "FALSE",
				TimeSpan ts => ts.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture),
				IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
				_ => val.ToString() ?? string.Empty,
			};

			if (str.Length == 0) {
				return string.Empty;
			}
			if (str.Length <= 32 && _pool.Count < 65536) {
				if (_pool.TryGetValue(str, out string? cached)) {
					return cached;
				}
				_pool[str] = str;
			}
			return str;
		}

		private NumberFormat? GetFormat(IExcelDataReader reader, int col) {
			string? formatString;
			try {
				formatString = reader.GetNumberFormatString(col);
			} catch {
				return null;
			}
			if (string.IsNullOrEmpty(formatString) || formatString.Equals("General", StringComparison.OrdinalIgnoreCase) || formatString == "@") {
				return null;
			}
			if (!_formats.TryGetValue(formatString, out NumberFormat? format)) {
				NumberFormat parsed = new(formatString);
				format = parsed.IsValid ? parsed : null;
				_formats[formatString] = format;
			}
			return format;
		}

		private string FormatNumeric(IExcelDataReader reader, int col, double d) {
			NumberFormat? format = GetFormat(reader, col);
			if (format is not null) {
				try {
					return format.Format(d, CultureInfo.InvariantCulture);
				} catch {
				}
			}
			return d.ToString("G15", CultureInfo.InvariantCulture);
		}

		private string FormatDate(IExcelDataReader reader, int col, DateTime dt) {
			NumberFormat? format = GetFormat(reader, col);
			if (format is { IsDateTimeFormat: true }) {
				try {
					return format.Format(dt, CultureInfo.InvariantCulture);
				} catch {
				}
			}
			return dt.TimeOfDay == TimeSpan.Zero
				? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
				: dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
		}
	}
}
