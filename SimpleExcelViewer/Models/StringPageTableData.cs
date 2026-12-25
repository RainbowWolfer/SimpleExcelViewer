using SimpleExcelViewer.Interfaces;

namespace SimpleExcelViewer.Models;

/// <summary>
/// 面向 Excel / JSON Lines 的页式行引用表：每行直接持有解析阶段产生的 string[]（零二次拷贝），
/// 行宽可变、列数可随后续数据增长；支持首屏秒开 + 后台流式追加。
/// </summary>
public sealed class StringPageTableData : ITableData {
	private const int PageShift = 12; // 每页 4096 行
	private const int PageSize = 1 << PageShift;
	private const int PageMask = PageSize - 1;

	private readonly Lock _publishLock = new();
	private string[] _columnNames = [];
	private string[][][] _pages = new string[16][][];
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

	/// <summary>
	/// 追加新列名（JSON Lines 后续行出现新键时）。
	/// </summary>
	public void AppendColumns(IReadOnlyList<string> newColumnNames) {
		if (newColumnNames.Count == 0) {
			return;
		}
		lock (_publishLock) {
			string[] grown = new string[_columnNames.Length + newColumnNames.Count];
			Array.Copy(_columnNames, grown, _columnNames.Length);
			for (int i = 0; i < newColumnNames.Count; i++) {
				grown[_columnNames.Length + i] = newColumnNames[i];
			}
			_columnNames = grown;
		}
	}

	/// <summary>
	/// 批量追加行。调用方必须保证每个 string[] 行在追加后不再被修改（表内直接持有引用）。
	/// </summary>
	public void AppendRowsBatch(List<string[]> batch, bool notify = true) {
		if (batch.Count == 0) {
			return;
		}

		lock (_publishLock) {
			int curRows = _rowCount;
			for (int i = 0; i < batch.Count; i++) {
				int targetRow = curRows + i;
				int pageIdx = targetRow >> PageShift;
				if (pageIdx >= _pageCount) {
					if (pageIdx >= _pages.Length) {
						string[][][] next = new string[_pages.Length * 2][][];
						Array.Copy(_pages, next, _pages.Length);
						_pages = next;
					}
					_pages[pageIdx] = new string[PageSize][];
					_pageCount = pageIdx + 1;
				}
				_pages[pageIdx][targetRow & PageMask] = batch[i];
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

	public void NotifyRowsChanged() => RowsChanged?.Invoke();

	public string GetColumnName(int index) {
		string[] cols = _columnNames;
		return (uint)index < (uint)cols.Length ? cols[index] : string.Empty;
	}

	public string GetCellText(int row, int column) {
		if ((uint)row >= (uint)_rowCount || column < 0) {
			return string.Empty;
		}
		string[][][] pages = _pages;
		int pageIdx = row >> PageShift;
		if ((uint)pageIdx >= (uint)pages.Length) {
			return string.Empty;
		}
		string[][]? page = pages[pageIdx];
		string[]? cells = page?[row & PageMask];
		if (cells is null || (uint)column >= (uint)cells.Length) {
			return string.Empty;
		}
		return cells[column] ?? string.Empty;
	}

	public void Dispose() {
		lock (_publishLock) {
			_pages = [];
			_pageCount = 0;
			_rowCount = 0;
		}
	}
}
