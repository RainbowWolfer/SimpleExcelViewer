using System;
using System.Collections.Generic;
using System.Windows.Threading;

namespace FastWpfGrid;

public partial class FastGridControl {
	public event Action? FinishInvalidating;

	private readonly record struct CellCoord(int Row, int Column);

	private bool _isInvalidated;
	private bool _isInvalidatedAll;
	private bool _invalidatedGridHeader;
	private readonly HashSet<int> _invalidatedRows = [];
	private readonly HashSet<int> _invalidatedColumns = [];
	private readonly HashSet<CellCoord> _invalidatedCells = [];
	private readonly HashSet<int> _invalidatedRowHeaders = [];
	private readonly HashSet<int> _invalidatedColumnHeaders = [];

	private readonly struct InvalidationContext : IDisposable {
		private readonly FastGridControl _grid;

		internal InvalidationContext(FastGridControl grid) {
			_grid = grid;
			_grid.EnterInvalidation();
		}

		public void Dispose() => _grid.LeaveInvalidation();
	}

	private int _invalidationCount;

	private void LeaveInvalidation() {
		_invalidationCount--;
		if (_invalidationCount == 0 && _isInvalidated) {
			RenderGrid();
		}
	}

	private void EnterInvalidation() => _invalidationCount++;

	private InvalidationContext CreateInvalidationContext() => new(this);

	private void CheckInvalidation() {
		if (hasDisposed || _isInvalidated || _invalidationCount > 0) {
			return;
		}
		_ = Dispatcher.BeginInvoke(DispatcherPriority.Render, RenderInvoked);
	}

	private void RenderInvoked() {
		if (!_isInvalidated) {
			return;
		}
		RenderGrid();
	}

	public void InvalidateAll() {
		CheckInvalidation();
		_isInvalidatedAll = true;
		_isInvalidated = true;
	}

	public void InvalidateRowHeader(int row) {
		CheckInvalidation();
		_isInvalidated = true;
		_invalidatedRowHeaders.Add(row);
	}

	public void InvalidateColumnHeader(int column) {
		CheckInvalidation();
		_isInvalidated = true;
		_invalidatedColumnHeaders.Add(column);
	}

	public void InvalidateColumn(int column) {
		CheckInvalidation();
		_isInvalidated = true;
		_invalidatedColumns.Add(column);
		_invalidatedColumnHeaders.Add(column);
	}

	public void InvalidateRow(int row) {
		CheckInvalidation();
		_isInvalidated = true;
		_invalidatedRows.Add(row);
		_invalidatedRowHeaders.Add(row);
	}

	public void InvalidateCell(int row, int column) {
		CheckInvalidation();
		_isInvalidated = true;
		_invalidatedCells.Add(new CellCoord(row, column));
	}

	public void InvalidateGridHeader() {
		CheckInvalidation();
		_isInvalidated = true;
		_invalidatedGridHeader = true;
	}

	public void InvalidateCell(FastGridCellAddress cell) {
		if (cell.IsEmpty) {
			return;
		}
		if (cell.IsGridHeader) {
			InvalidateGridHeader();
			return;
		}
		if (cell.IsRowHeader) {
			InvalidateRowHeader(cell.Row!.Value);
			return;
		}
		if (cell.IsColumnHeader) {
			InvalidateColumnHeader(cell.Column!.Value);
			return;
		}
		InvalidateCell(cell.Row!.Value, cell.Column!.Value);
	}

	private void ClearInvalidation() {
		_invalidatedRows.Clear();
		_invalidatedColumns.Clear();
		_invalidatedCells.Clear();
		_invalidatedColumnHeaders.Clear();
		_invalidatedRowHeaders.Clear();
		_pendingScrollX = 0;
		_pendingScrollY = 0;
		_isInvalidated = false;
		_isInvalidatedAll = false;
		_invalidatedGridHeader = false;
	}

	private bool ShouldDrawCell(int row, int column) {
		if (!_isInvalidated || _isInvalidatedAll) {
			return true;
		}
		return _invalidatedRows.Contains(row)
			|| _invalidatedColumns.Contains(column)
			|| _invalidatedCells.Contains(new CellCoord(row, column));
	}

	private bool ShouldDrawRowHeader(int row) {
		if (!_isInvalidated || _isInvalidatedAll) {
			return true;
		}
		return _invalidatedRows.Contains(row) || _invalidatedRowHeaders.Contains(row);
	}

	private bool ShouldDrawColumnHeader(int column) {
		if (!_isInvalidated || _isInvalidatedAll) {
			return true;
		}
		return _invalidatedColumns.Contains(column) || _invalidatedColumnHeaders.Contains(column);
	}

	private bool ShouldDrawGridHeader() {
		if (!_isInvalidated || _isInvalidatedAll) {
			return true;
		}
		return _invalidatedGridHeader;
	}

	public void InvalidateModelCell(int row, int column) => InvalidateCell(ModelToReal(new FastGridCellAddress(row, column)));
	public void InvalidateModelRowHeader(int row) => InvalidateCell(ModelToReal(new FastGridCellAddress(row, null)));
	public void InvalidateModelRow(int row) => InvalidateRow(_rowSizes.ModelToReal(row));
	public void InvalidateModelColumnHeader(int column) => InvalidateCell(ModelToReal(new FastGridCellAddress(null, column)));
	public void InvalidateModelColumn(int column) => InvalidateColumn(_columnSizes.ModelToReal(column));
}