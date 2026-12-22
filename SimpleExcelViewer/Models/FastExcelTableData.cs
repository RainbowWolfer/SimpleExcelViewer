using ExcelDataReader;
using SimpleExcelViewer.Interfaces;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

namespace SimpleExcelViewer.Models;

/// <summary>
/// 面向 Excel (.xlsx / .xls) 工作表的页式紧凑字符串表，内置高频短字符串局部去重池，支持首屏秒开 + 后台流式追加。
/// </summary>
public sealed class StringPageTableData : ITableData {
	private const int PageShift = 12; // 每页 4096 行
	private const int PageSize = 1 << PageShift;
	private const int PageMask = PageSize - 1;

	private readonly Lock _publishLock = new();
	private string[] _columnNames = [];
	private string[][] _pages = new string[16][];
	private int _pageCount;
	private volatile int _rowCount;
	private volatile bool _isLoading = true;
	private volatile bool _isCompleted;

	public string SheetName { get; }
	public int RowCount => _rowCount;
	public int ColumnCount => _columnNames.Length;
	public bool IsLoading => _isLoading;
	public bool IsCompleted => _isCompleted;

	public event Action? RowsChanged;

	public StringPageTableData(string sheetName) {
		SheetName = sheetName;
	}

	public void InitializeColumns(string[] columnNames) {
		lock (_publishLock) {
			_columnNames = columnNames;
		}
	}

	public void AppendRowsBatch(List<string[]> batch, bool notify = true) {
		if (batch.Count == 0) {
			return;
		}

		lock (_publishLock) {
			int colCount = _columnNames.Length;
			if (colCount == 0) {
				return;
			}

			int curRows = _rowCount;
			for (int i = 0; i < batch.Count; i++) {
				int targetRow = curRows + i;
				int pageIdx = targetRow >> PageShift;
				int rowInPage = targetRow & PageMask;

				if (pageIdx >= _pageCount) {
					if (pageIdx >= _pages.Length) {
						string[][] next = new string[_pages.Length * 2][];
						Array.Copy(_pages, next, _pages.Length);
						_pages = next;
					}
					_pages[pageIdx] = new string[PageSize * colCount];
					_pageCount = pageIdx + 1;
				}

				string[] page = _pages[pageIdx];
				string[] src = batch[i];
				int dstBase = rowInPage * colCount;
				int copyCols = Math.Min(colCount, src.Length);
				Array.Copy(src, 0, page, dstBase, copyCols);
				for (int c = copyCols; c < colCount; c++) {
					page[dstBase + c] = string.Empty;
				}
			}

			_rowCount = curRows + batch.Count;
		}

		if (notify) {
			RowsChanged?.Invoke();
		}
	}

	public void MarkCompleted(bool completed = true) {
		_isLoading = false;
		_isCompleted = completed;
		RowsChanged?.Invoke();
	}

	public string GetColumnName(int index) {
		string[] cols = _columnNames;
		return (uint)index < (uint)cols.Length ? cols[index] : string.Empty;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public string GetCellText(int row, int column) {
		int totalRows = _rowCount;
		int colCount = _columnNames.Length;
		if ((uint)row >= (uint)totalRows || (uint)column >= (uint)colCount) {
			return string.Empty;
		}

		string[][] pages = _pages;
		int pageIdx = row >> PageShift;
		if ((uint)pageIdx >= (uint)pages.Length) {
			return string.Empty;
		}
		string[]? page = pages[pageIdx];
		if (page is null) {
			return string.Empty;
		}
		return page[(row & PageMask) * colCount + column] ?? string.Empty;
	}

	public bool TryFindNext(
		string query,
		int startRow,
		int startCol,
		bool forward,
		bool matchCase,
		IReadOnlyList<int>? visibleColumnMap,
		bool isTransposed,
		out int foundDataRow,
		out int foundDataCol
	) {
		foundDataRow = -1;
		foundDataCol = -1;
		int totalRows = _rowCount;
		int totalCols = _columnNames.Length;
		if (string.IsNullOrEmpty(query) || totalRows <= 0 || totalCols <= 0) {
			return false;
		}

		IReadOnlyList<int> colMap = visibleColumnMap is { Count: > 0 } ? visibleColumnMap : CreateDefaultMap(totalCols);
		int mapCount = colMap.Count;
		if (mapCount == 0) {
			return false;
		}

		StringComparison comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
		int curRow = Math.Clamp(startRow, 0, totalRows - 1);
		int curMapIdx = 0;
		for (int m = 0; m < mapCount; m++) {
			if (colMap[m] == startCol) {
				curMapIdx = m;
				break;
			}
		}

		int step = forward ? 1 : -1;
		int initialMapStart = curMapIdx + step;

		for (int rStep = 0; rStep <= totalRows; rStep++) {
			int r;
			int cStart;
			int cEnd;

			if (rStep == 0) {
				r = curRow;
				cStart = initialMapStart;
				cEnd = forward ? mapCount : -1;
			} else if (rStep == totalRows) {
				r = curRow;
				cStart = forward ? 0 : mapCount - 1;
				cEnd = forward ? curMapIdx + 1 : curMapIdx - 1;
			} else {
				r = forward
					? (curRow + rStep) % totalRows
					: (curRow - rStep + totalRows) % totalRows;
				cStart = forward ? 0 : mapCount - 1;
				cEnd = forward ? mapCount : -1;
			}

			if ((forward && cStart >= cEnd) || (!forward && cStart <= cEnd)) {
				continue;
			}

			for (int m = cStart; m != cEnd; m += step) {
				int dataCol = colMap[m];
				string text = GetCellText(r, dataCol);
				if (text.Length >= query.Length && text.Contains(query, comparison)) {
					foundDataRow = r;
					foundDataCol = dataCol;
					return true;
				}
			}
		}

		return false;
	}

	private static int[] CreateDefaultMap(int count) {
		int[] map = new int[count];
		for (int i = 0; i < count; i++) {
			map[i] = i;
		}
		return map;
	}

	public void Dispose() {
		lock (_publishLock) {
			_pages = [];
			_pageCount = 0;
			_rowCount = 0;
		}
	}
}

internal static class ExcelSheetStreamReader {
	public static void ReadSheetRows(
		IExcelDataReader reader,
		StringPageTableData targetSheet,
		int maxFirstPaintRows,
		Action? onFirstPaintReady,
		Action<int>? onProgressTick,
		CancellationToken token
	) {
		Dictionary<string, string> stringPool = new(4096, StringComparer.Ordinal);
		int colCount = reader.FieldCount;
		if (colCount <= 0) {
			targetSheet.InitializeColumns([]);
			targetSheet.MarkCompleted(true);
			onFirstPaintReady?.Invoke();
			return;
		}

		if (!reader.Read()) {
			targetSheet.InitializeColumns([]);
			targetSheet.MarkCompleted(true);
			onFirstPaintReady?.Invoke();
			return;
		}

		string[] headers = new string[colCount];
		for (int c = 0; c < colCount; c++) {
			string h = FormatExcelValue(reader, c, stringPool).Trim();
			headers[c] = string.IsNullOrEmpty(h) ? $"Column {c + 1}" : h;
		}
		targetSheet.InitializeColumns(headers);

		List<string[]> batch = new(Math.Max(256, maxFirstPaintRows));
		bool firstPaintFired = false;
		long lastTick = Environment.TickCount64;
		int totalRead = 0;

		while (!token.IsCancellationRequested && reader.Read()) {
			string[] row = new string[colCount];
			bool anyNonEmpty = false;
			for (int c = 0; c < colCount; c++) {
				string val = FormatExcelValue(reader, c, stringPool);
				row[c] = val;
				if (val.Length > 0) {
					anyNonEmpty = true;
				}
			}

			if (!anyNonEmpty && colCount > 0) {
				// 依然保留中间空行以对齐 Excel 行号
			}

			batch.Add(row);
			totalRead++;

			if (!firstPaintFired && batch.Count >= maxFirstPaintRows) {
				targetSheet.AppendRowsBatch(batch, notify: false);
				batch.Clear();
				firstPaintFired = true;
				onFirstPaintReady?.Invoke();
				lastTick = Environment.TickCount64;
				continue;
			}

			if (batch.Count >= 4096) {
				long now = Environment.TickCount64;
				bool shouldNotify = now - lastTick >= 60;
				targetSheet.AppendRowsBatch(batch, notify: shouldNotify);
				batch.Clear();
				if (shouldNotify) {
					onProgressTick?.Invoke(totalRead);
					lastTick = now;
				}
			}
		}

		if (batch.Count > 0) {
			targetSheet.AppendRowsBatch(batch, notify: firstPaintFired);
			batch.Clear();
		}

		if (!firstPaintFired) {
			firstPaintFired = true;
			onFirstPaintReady?.Invoke();
		}

		targetSheet.MarkCompleted(!token.IsCancellationRequested);
	}

	private static string FormatExcelValue(IExcelDataReader reader, int col, Dictionary<string, string> pool) {
		if (reader.IsDBNull(col)) {
			return string.Empty;
		}

		object? val = reader.GetValue(col);
		if (val is null) {
			return string.Empty;
		}

		string str = val switch {
			string s => s,
			double d => d.ToString("G15", CultureInfo.InvariantCulture),
			DateTime dt => dt.TimeOfDay == TimeSpan.Zero
				? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
				: dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
			bool b => b ? "TRUE" : "FALSE",
			IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
			_ => val.ToString() ?? string.Empty,
		};

		if (str.Length == 0) {
			return string.Empty;
		}

		if (str.Length <= 32 && pool.Count < 32768) {
			if (pool.TryGetValue(str, out string? cached)) {
				return cached;
			}
			pool[str] = str;
		}
		return str;
	}
}