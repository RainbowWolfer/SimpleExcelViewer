using System.Windows;
using System.Windows.Input;

namespace FastWpfGrid;

public interface IFastGridView {
	FrameworkElement Control { get; }

	void InvalidateAll();
	void InvalidateModelCell(int row, int column);
	void InvalidateModelRowHeader(int row);
	void InvalidateModelRow(int row);
	void InvalidateModelColumnHeader(int column);
	void InvalidateModelColumn(int column);
	void InvalidateGridHeader();

	void NotifyRefresh(NotifyRefreshParameter? parameter = null);
	void NotifyColumnArrangeChanged();
	void NotifyRowArrangeChanged();

	bool AllowFlexibleRows { get; set; }

	SelectionRect? GetSelectionRect();
	void HandleCommand(FastGridCellAddress address, object command);
	void SelectAll();

	void SetColumnHeaderHeight(int height);
	void SetRowHeaderWidth(int width);

	void SelectCell(int? row, int? column);
	void SelectRect(SelectionRect? rect);
	void BringIntoView(SimpleCellAddress cell);

	void SetColumnWidth(int width, params int[] columnIndexes);
	void AutoColumnWidth();
	int GetColumnWidth(int columnIndex);

	void ApplyLayout();
	void CopyCurrentCells(bool includeHeaders = false);

	bool MoveCurrentCell(int? row, int? col, KeyEventArgs? e = null);
	bool HandleCursorMove(KeyEventArgs e);
}