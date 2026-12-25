using System;
using System.Windows;
using System.Windows.Media.Imaging;

namespace FastWpfGrid;

public partial class FastGridControl {
	public int FirstVisibleColumnScrollIndex;
	public int FirstVisibleRowScrollIndex;
	private int _modelRowCount;
	private int _modelColumnCount;

	private int _realRowCount;
	private int _realColumnCount;

	private readonly SeriesSizes _rowSizes = new();
	private readonly SeriesSizes _columnSizes = new();

	public int VisibleRowCount => _rowSizes.GetVisibleScrollCount(FirstVisibleRowScrollIndex, GridScrollAreaHeight);

	public int VisibleColumnCount => _columnSizes.GetVisibleScrollCount(FirstVisibleColumnScrollIndex, GridScrollAreaWidth);

	private int GetRowTop(int row) {
		if (row < _rowSizes.FrozenCount) {
			return _rowSizes.GetFrozenPosition(row) + ColumnHeaderHeight;
		}
		return _rowSizes.GetSizeSum(FirstVisibleRowScrollIndex, row - _rowSizes.FrozenCount) + ColumnHeaderHeight + FrozenHeight;
	}

	private int GetColumnLeft(int column) {
		if (column < _columnSizes.FrozenCount) {
			return _columnSizes.GetFrozenPosition(column) + RowHeaderWidth;
		}
		return _columnSizes.GetSizeSum(FirstVisibleColumnScrollIndex, column - _columnSizes.FrozenCount) + RowHeaderWidth + FrozenWidth;
	}

	private IntRect GetCellRect(int row, int column) => new(
		new IntPoint(GetColumnLeft(column), GetRowTop(row)),
		new IntSize(_columnSizes.GetSizeByRealIndex(column) + 1, _rowSizes.GetSizeByRealIndex(row) + 1)
	);

	private IntRect GetContentRect(IntRect rect) => rect.GrowSymmetrical(-CellPaddingHorizontal, -CellPaddingVertical);

	private IntRect GetRowHeaderRect(int row) => new(
		new IntPoint(0, GetRowTop(row)),
		new IntSize(RowHeaderWidth + 1, _rowSizes.GetSizeByRealIndex(row) + 1)
	);

	internal IntRect GetColumnHeaderRect(int column) => new(
		topLeft: new IntPoint(GetColumnLeft(column), 0),
		size: new IntSize(
			width: _columnSizes.GetSizeByRealIndex(column) + 1,
			height: ColumnHeaderHeight + 1
		)
	);

	private IntRect GetColumnHeadersScrollRect() {
		int width = Math.Max(0, GridScrollAreaWidth - 1);
		return new IntRect(new IntPoint(RowHeaderWidth + FrozenWidth + 1, 0), new IntSize(width, ColumnHeaderHeight + 1));
	}

	private IntRect GetRowHeadersScrollRect() {
		int height = Math.Max(0, GridScrollAreaHeight - 1);
		return new IntRect(new IntPoint(0, ColumnHeaderHeight + FrozenHeight + 1), new IntSize(RowHeaderWidth + 1, height));
	}

	private IntRect GetFrozenColumnsRect() {
		int height = Math.Max(0, GridScrollAreaHeight - 1);
		return new IntRect(
			new IntPoint(RowHeaderWidth + 1, ColumnHeaderHeight + FrozenHeight + 1),
			new IntSize(_columnSizes.FrozenSize, height)
		);
	}

	private IntRect GetFrozenRowsRect() {
		int width = Math.Max(0, GridScrollAreaWidth - 1);
		return new IntRect(
			new IntPoint(RowHeaderWidth + FrozenWidth + 1, ColumnHeaderHeight + 1),
			new IntSize(width, _rowSizes.FrozenSize)
		);
	}

	public Rect GetColumnHeaderRectangle(int modelColumnIndex) {
		Rect rect = GetColumnHeaderRect(_columnSizes.ModelToReal(modelColumnIndex)).ToRect();
		Point pt = Image.PointToScreen(rect.TopLeft);
		return new Rect(pt, rect.Size);
	}

	public int? GetResizingColumn(Point pt) {
		if (pt.Y > ColumnHeaderHeight) {
			return null;
		}

		int frozenWidth = FrozenWidth;
		if ((int)pt.X - RowHeaderWidth <= frozenWidth + ColumnResizeThreshold) {
			if ((int)pt.X - RowHeaderWidth >= frozenWidth - ColumnResizeThreshold && (int)pt.X - RowHeaderWidth <= FrozenWidth - ColumnResizeThreshold) {
				return _columnSizes.FrozenCount - 1;
			}
			int index = _columnSizes.GetFrozenIndexOnPosition((int)pt.X - RowHeaderWidth);
			int begin = _columnSizes.GetPositionByRealIndex(index) + RowHeaderWidth;
			int end = begin + _columnSizes.GetSizeByRealIndex(index);
			if (pt.X >= begin - ColumnResizeThreshold && pt.X <= begin + ColumnResizeThreshold) {
				return index - 1;
			}
			if (pt.X >= end - ColumnResizeThreshold && pt.X <= end + ColumnResizeThreshold) {
				return index;
			}
		} else {
			int scrollXStart = _columnSizes.GetPositionByScrollIndex(FirstVisibleColumnScrollIndex);
			int index = _columnSizes.GetScrollIndexOnPosition((int)pt.X - RowHeaderWidth - frozenWidth + scrollXStart);
			int begin = _columnSizes.GetPositionByScrollIndex(index) + RowHeaderWidth + frozenWidth - scrollXStart;
			int end = begin + _columnSizes.GetSizeByScrollIndex(index);
			if (pt.X >= begin - ColumnResizeThreshold && pt.X <= begin + ColumnResizeThreshold) {
				return index - 1 + _columnSizes.FrozenCount;
			}
			if (pt.X >= end - ColumnResizeThreshold && pt.X <= end + ColumnResizeThreshold) {
				return index + _columnSizes.FrozenCount;
			}
		}
		return null;
	}

	private static int? GetSeriesIndexOnPosition(double position, int headerSize, SeriesSizes series, int firstVisible, bool ignoreFrozen = false) {
		if (position <= headerSize) {
			return null;
		}

		int frozenSize = series.FrozenSize;
		if (!ignoreFrozen && position <= headerSize + frozenSize) {
			return series.GetFrozenIndexOnPosition((int)Math.Round(position - headerSize));
		}

		int relative = (int)Math.Round(position - headerSize - frozenSize);
		if (relative < 0) {
			return null;
		}

		int scrollCount = series.ScrollCount;
		if (scrollCount <= 0) {
			return null;
		}

		int accumulated = 0;
		for (int scrollIdx = Math.Max(0, firstVisible); scrollIdx < scrollCount; scrollIdx++) {
			accumulated += series.GetSizeByScrollIndex(scrollIdx);
			if (relative <= accumulated) {
				return scrollIdx + series.FrozenCount;
			}
		}

		return scrollCount - 1 + series.FrozenCount;
	}

	public FastGridCellAddress GetCellAddress(Point pt) {
		if (pt.X <= RowHeaderWidth && pt.Y < ColumnHeaderHeight) {
			return FastGridCellAddress.GridHeader;
		}
		if (pt.X >= GridScrollAreaWidth + RowHeaderWidth + FrozenWidth) {
			return FastGridCellAddress.Empty;
		}
		if (pt.Y >= GridScrollAreaHeight + ColumnHeaderHeight + FrozenHeight) {
			return FastGridCellAddress.Empty;
		}

		int? row = GetSeriesIndexOnPosition(pt.Y, ColumnHeaderHeight, _rowSizes, FirstVisibleRowScrollIndex);
		int? col = GetSeriesIndexOnPosition(pt.X, RowHeaderWidth, _columnSizes, FirstVisibleColumnScrollIndex);

		return new FastGridCellAddress(row, col);
	}

	public void ScrollCurrentCellIntoView() => ScrollIntoView(CurrentCell);

	public void ScrollModelIntoView(FastGridCellAddress cell) => ScrollIntoView(ModelToReal(cell));

	public void ScrollIntoView(FastGridCellAddress cell) {
		if (cell.Row.HasValue && cell.Row.Value >= _rowSizes.FrozenCount) {
			int newRow = _rowSizes.ScrollInView(FirstVisibleRowScrollIndex, cell.Row.Value - _rowSizes.FrozenCount, GridScrollAreaHeight);
			ScrollContent(newRow, FirstVisibleColumnScrollIndex);
		}

		if (cell.Column.HasValue && cell.Column.Value >= _columnSizes.FrozenCount) {
			int newColumn = _columnSizes.ScrollInView(FirstVisibleColumnScrollIndex, cell.Column.Value - _columnSizes.FrozenCount, GridScrollAreaWidth);
			ScrollContent(FirstVisibleRowScrollIndex, newColumn);
		}

		AdjustScrollBarPositions();
	}

	public FastGridCellAddress CurrentCell {
		get => CanSelect ? _currentCell : FastGridCellAddress.Empty;
		set => MoveCurrentCell(value.Row, value.Column);
	}

	public int? CurrentRow {
		get => CurrentCell.IsCell ? CurrentCell.Row : null;
		set => CurrentCell = CurrentCell.ChangeRow(value);
	}

	public int? CurrentColumn {
		get => CurrentCell.IsCell ? CurrentCell.Column : null;
		set => CurrentCell = CurrentCell.ChangeColumn(value);
	}

	public void NotifyColumnArrangeChanged() {
		UpdateSeriesCounts();
		FixCurrentCellAndSetSelectionToCurrentCell();
		AdjustScrollbars();
		FixScrollPosition();
		InvalidateAll();
	}

	public void NotifyRowArrangeChanged() {
		UpdateSeriesCounts();
		FixCurrentCellAndSetSelectionToCurrentCell();
		AdjustScrollbars();
		FixScrollPosition();
		InvalidateAll();
	}

	private void UpdateSeriesCounts() {
		_rowSizes.Count = _modelRowCount;
		_columnSizes.Count = _modelColumnCount;

		if (_model != null) {
			_rowSizes.SetExtraordinaryIndexes(_model.HiddenRows, _model.FrozenRows);
			_columnSizes.SetExtraordinaryIndexes(_model.HiddenColumns, _model.FrozenColumns);
		}

		_realRowCount = _rowSizes.RealCount;
		_realColumnCount = _columnSizes.RealCount;
	}

	public int FrozenWidth => _columnSizes.FrozenSize;

	public int FrozenHeight => _rowSizes.FrozenSize;

	private IntRect GetScrollRect() {
		int width = Math.Max(0, GridScrollAreaWidth - 1);
		int height = Math.Max(0, GridScrollAreaHeight - 1);
		return new IntRect(
			new IntPoint(RowHeaderWidth + FrozenWidth + 1, ColumnHeaderHeight + FrozenHeight + 1),
			new IntSize(width, height)
		);
	}

	private IntRect GetGridHeaderRect() => new(new IntPoint(0, 0), new IntSize(RowHeaderWidth + 1, ColumnHeaderHeight + 1));

	internal FastGridCellAddress RealToModel(FastGridCellAddress address) => new(
		address.Row.HasValue ? _rowSizes.RealToModel(address.Row.Value) : null,
		address.Column.HasValue ? _columnSizes.RealToModel(address.Column.Value) : null,
		address.IsGridHeader
	);

	private FastGridCellAddress ModelToReal(FastGridCellAddress address) => new(
		address.Row.HasValue ? _rowSizes.ModelToReal(address.Row.Value) : null,
		address.Column.HasValue ? _columnSizes.ModelToReal(address.Column.Value) : null,
		address.IsGridHeader
	);

	private void OnAllowFlexibleRowsPropertyChanged() {
		RecountRowHeights();
		RecountColumnWidths();
		ApplyLayout();
		AdjustScrollbars();
		AdjustScrollBarPositions();
		InvalidateAll();
	}

	private void SetExtraordinaryRealColumns() {
		if (_model != null) {
			_columnSizes.SetExtraordinaryIndexes(_model.HiddenColumns, _model.FrozenColumns);
		}
	}

	private void RecountColumnWidths() {
		_columnSizes.Clear();
		SetExtraordinaryRealColumns();

		if (_drawBuffer == null || _model == null) {
			return;
		}

		_columnSizes.MaxSize = int.MaxValue;

		int rowCount = _modelRowCount;
		int colCount = _modelColumnCount;

		for (int col = 0; col < colCount; col++) {
			PutAutoColumnWidth(col, _model.GetColumnHeader(this, col));
		}

		int visRows = VisibleRowCount;
		int row0 = FirstVisibleRowScrollIndex;
		int endRow = Math.Min(row0 + Math.Max(visRows, 64), rowCount);
		for (int row = row0; row < endRow; row++) {
			for (int col = 0; col < colCount; col++) {
				PutAutoColumnWidth(col, _model.GetCell(this, row, col));
			}
		}
		if (rowCount - 1 >= endRow) {
			int lastRow = rowCount - 1;
			for (int col = 0; col < colCount; col++) {
				PutAutoColumnWidth(col, _model.GetCell(this, lastRow, col));
			}
		}

		_columnSizes.BuildIndex();
	}

	private void PutAutoColumnWidth(int modelColumn, in FastGridCell cell) {
		int width = ColumnWidthFromContent(modelColumn, GetCellContentWidth(in cell, _columnSizes.MaxSize));
		_columnSizes.PutSizeOverride(modelColumn, width);
	}

	private void SetExtraordinaryRealRows() {
		if (_model != null) {
			_rowSizes.SetExtraordinaryIndexes(_model.HiddenRows, _model.FrozenRows);
		}
	}

	private void RecountRowHeights() {
		_rowSizes.Clear();
		SetExtraordinaryRealRows();
		if (_drawBuffer == null) {
			return;
		}

		if (GridScrollAreaHeight > 16) {
			_rowSizes.MaxSize = GridScrollAreaHeight - 16;
		}

		CountVisibleRowHeights();
	}

	private bool CountVisibleRowHeights() {
		if (!AllowFlexibleRows) {
			return false;
		}

		bool changed = false;
		for (int realRow = 0; realRow < _rowSizes.FrozenCount; realRow++) {
			changed |= MeasureFlexibleRow(realRow);
		}

		int visibleCount = VisibleRowCount;
		for (int scrollRow = FirstVisibleRowScrollIndex; scrollRow < FirstVisibleRowScrollIndex + visibleCount; scrollRow++) {
			changed |= MeasureFlexibleRow(scrollRow + _rowSizes.FrozenCount);
		}

		if (changed) {
			_rowSizes.BuildIndex();
		}

		return changed;
	}

	private bool MeasureFlexibleRow(int realRow) {
		if (realRow < 0 || realRow >= _realRowCount) {
			return false;
		}

		int modelRow = _rowSizes.RealToModel(realRow);
		if (modelRow < 0 || _rowSizes.HasSizeOverride(modelRow)) {
			return false;
		}

		int colCount = _modelColumnCount;
		for (int col = 0; col < colCount; col++) {
			if (TryGetModelCell(modelRow, col, out FastGridCell cell)) {
				_rowSizes.PutSizeOverride(modelRow, GetCellContentHeight(in cell) + (2 * CellPaddingVertical) + 2 + RowHeightReserve);
			}
		}

		return true;
	}

	private void FixScrollPosition() {
		if (FirstVisibleRowScrollIndex >= Vscroll.Maximum) {
			FirstVisibleRowScrollIndex = (int)Vscroll.Maximum;
		}
		if (FirstVisibleColumnScrollIndex >= Hscroll.Maximum) {
			FirstVisibleColumnScrollIndex = (int)Hscroll.Maximum;
		}

		ClearSelectedCells();
		if (CurrentCell.Row.HasValue && CurrentCell.Row >= _realRowCount) {
			_currentCell = CurrentCell.ChangeRow(_realRowCount > 0 ? _realRowCount - 1 : null);
		}
		if (CurrentCell.Column.HasValue && CurrentCell.Column >= _realColumnCount) {
			_currentCell = CurrentCell.ChangeColumn(_realColumnCount > 0 ? _realColumnCount - 1 : null);
		}
		if (CurrentCell.IsCell) {
			Selection.SelectCell(new SimpleCellAddress(CurrentCell));
		}

		AdjustScrollBarPositions();
		OnChangeSelectedCells(false);
	}
}