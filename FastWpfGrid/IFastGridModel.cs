using System.Collections.Generic;
using System.Windows.Input;

namespace FastWpfGrid;

public interface IFastGridModel {
	IContextMenuCreator? GetContextMenu(IFastGridView grid, SelectionRect? selectionRect, FastGridCellAddress cell);

	int ColumnCount { get; }
	int RowCount { get; }

	bool EnableDragReorderColumn { get; }

	FastGridCellAddress CurrentSelectedCell { get; set; }

	FastGridCell GetCell(IFastGridView grid, int row, int column);
	FastGridCell GetRowHeader(IFastGridView view, int row);
	FastGridCell GetColumnHeader(IFastGridView view, int column);
	FastGridCell GetGridHeader(IFastGridView view);

	void AttachView(IFastGridView view);
	void DetachView(IFastGridView view);
	void HandleCommand(IFastGridView view, FastGridCellAddress address, object commandParameter, ref bool handled);

	HashSet<int> HiddenColumns { get; }
	HashSet<int> FrozenColumns { get; }
	HashSet<int> HiddenRows { get; }
	HashSet<int> FrozenRows { get; }

	FastGridLayout Layout { get; set; }
	void ApplyLayout();

	void UpdateColumnHeaderHeight(int height);
	void UpdateRowHeaderWidth(int width);

	int? GetColumnAutoPadding(int column);
	int? GetColumnMinWidth(int column);
	int? GetColumnMaxWidth(int column);
	int? GetColumnDragMinWidth(int column);
	int? GetColumnDragMaxWidth(int column);

	int GetRealRowIndex(int row);

	void HandleDoubleClickCell(IFastGridView view, FastGridCellAddress cell);
	void OnInvalidatingFinished();
	void OnColumnReorder(int startIndex, int targetIndex);
	void SelectionChanged(SelectionRect? selectionRect);
	void OnCellClicked(IFastGridView view, FastGridCellAddress cell);
	bool HandleKeyDown(IFastGridView view, KeyEventArgs args);
}