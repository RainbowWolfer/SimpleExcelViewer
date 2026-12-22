using System.Text;

namespace SimpleExcelViewer.Interfaces;

public readonly record struct CellMatch(int Row, int Column);

public interface ITableData : IDisposable {
	string SheetName { get; }
	int RowCount { get; }
	int ColumnCount { get; }
	bool IsLoading { get; }
	bool IsCompleted { get; }

	event Action? RowsChanged;

	string GetColumnName(int index);
	string GetCellText(int row, int column);

	/// <summary>
	/// 从指定模型坐标的下一格（或上一格）开始极速查找包含关键字的单元格，支持环绕查找。
	/// </summary>
	bool TryFindNext(
		string query,
		int startRow,
		int startCol,
		bool forward,
		bool matchCase,
		IReadOnlyList<int>? visibleColumnMap,
		bool isTransposed,
		out int foundDataRow,
		out int foundDataCol
	);
}

public interface ITableBook : IDisposable {
	string FilePath { get; }
	string FormatDescription { get; }
	string EncodingDescription { get; }
	string DelimiterDescription { get; }
	IReadOnlyList<ITableData> Sheets { get; }
	bool IsBackgroundLoading { get; }
	bool IsInterrupted { get; }
	double? BackgroundProgress { get; }
	string BackgroundStatus { get; }

	event Action? StatusChanged;

	void InterruptLoading();
	void PrioritizeSheet(int sheetIndex);
}