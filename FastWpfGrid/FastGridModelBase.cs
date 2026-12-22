using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace FastWpfGrid;

public delegate void AfterSelectionChanged(FastGridModelBase sender, SelectionRect? selectionRect);

public abstract class FastGridModelBase : BindableBaseInternal, IFastGridModel {
	public event AfterSelectionChanged? AfterSelectionChanged;
	public event Action? Loaded;

	private readonly List<WeakReference<IFastGridView>> _grids = [];

	public HashSet<int> HiddenRows { get; private set; } = [];
	public HashSet<int> FrozenRows { get; private set; } = [];
	public HashSet<int> HiddenColumns { get; private set; } = [];
	public HashSet<int> FrozenColumns { get; private set; } = [];

	public FastGridLayout Layout {
		get;
		set {
			if (value is null) {
				return;
			}
			field = value;
			ApplyLayout();
		}
	} = new FastGridLayout();

	private bool hasLoaded = false;
	private FastGridCellAddress currentSelectedCell = new();

	public virtual bool EnableDragReorderColumn { get; protected set; } = false;

	public int ColumnCount {
		get => GetProperty(() => ColumnCount);
		protected set => SetProperty(() => ColumnCount, value);
	}

	public int RowCount {
		get => GetProperty(() => RowCount);
		protected set => SetProperty(() => RowCount, value);
	}

	protected FastGridModelBase(int columnCount, int rowCount) {
		ColumnCount = columnCount;
		RowCount = rowCount;
	}

	public virtual void UpdateRowCount(int rowCount) {
		RowCount = rowCount;
		NotifyRefresh(new NotifyRefreshParameter(false));
	}

	public virtual void UpdateColumnCount(int columnCount) {
		ColumnCount = columnCount;
		NotifyRefresh(new NotifyRefreshParameter(false));
	}

	public virtual void UpdateColumnAndRowCount(int columnCount, int rowCount, bool recountColumnWidths = false) {
		ColumnCount = columnCount;
		RowCount = rowCount;
		NotifyRefresh(new NotifyRefreshParameter(recountColumnWidths));
	}

	public virtual string GetCellText(int row, int column) => $"Row={row + 1}, Column={column + 1}";

	public virtual FastGridCell GetCell(IFastGridView view, int row, int column) => FastGridCell.CreateText(GetCellText(row, column));

	public virtual string GetRowHeaderText(int row) => (row + 1).ToString();

	public virtual FastGridCell GetRowHeader(IFastGridView view, int row) => FastGridCell.CreateText(GetRowHeaderText(row));

	public virtual string GetColumnHeaderText(int column) => $"Column {column + 1}";

	public virtual FastGridCell GetColumnHeader(IFastGridView view, int column) => FastGridCell.CreateText(GetColumnHeaderText(column), RenderTextAlignment.Center, isBold: true);

	public virtual FastGridCell GetGridHeader(IFastGridView view) => FastGridCell.Empty;

	public virtual void AttachView(IFastGridView view) {
		if (view is null) {
			return;
		}
		DetachView(view);
		_grids.Add(new WeakReference<IFastGridView>(view));
	}

	public virtual void DetachView(IFastGridView view) {
		for (int i = _grids.Count - 1; i >= 0; i--) {
			if (!_grids[i].TryGetTarget(out IFastGridView? existing) || ReferenceEquals(existing, view)) {
				_grids.RemoveAt(i);
			}
		}
	}

	protected void ForEachView(Action<IFastGridView> action) {
		if (_grids.Count == 0) {
			return;
		}

		if (_grids.Count == 1) {
			if (_grids[0].TryGetTarget(out IFastGridView? only)) {
				action(only);
				return;
			}
			_grids.Clear();
			return;
		}

		List<IFastGridView> alive = [];
		for (int i = _grids.Count - 1; i >= 0; i--) {
			if (_grids[i].TryGetTarget(out IFastGridView? view)) {
				alive.Add(view);
			} else {
				_grids.RemoveAt(i);
			}
		}

		for (int i = alive.Count - 1; i >= 0; i--) {
			action(alive[i]);
		}
	}

	private bool TryGetFirstView(out IFastGridView? view) {
		for (int i = 0; i < _grids.Count; i++) {
			if (!_grids[i].TryGetTarget(out view)) {
				_grids.RemoveAt(i);
				i--;
				continue;
			}
			return true;
		}
		view = null;
		return false;
	}

	public virtual void HandleCommand(IFastGridView view, FastGridCellAddress address, object commandParameter, ref bool handled) {
	}

	public void SetColumnArrange(HashSet<int> hidden, HashSet<int> frozen) {
		HiddenColumns = hidden;
		FrozenColumns = frozen;
		NotifyColumnArrangeChanged();
	}

	public void SetRowArrange(HashSet<int> hidden, HashSet<int> frozen) {
		HiddenRows = hidden;
		FrozenRows = frozen;
		NotifyRowArrangeChanged();
	}

	public virtual void SelectCell(int? row, int? column) => ForEachView(view => view.SelectCell(row, column));

	public virtual void SelectRect(SelectionRect? rect) => ForEachView(view => view.SelectRect(rect));

	public virtual void BringIntoView(SimpleCellAddress cell) => ForEachView(view => view.BringIntoView(cell));

	public void SetColumnWidth(int width, params int[] columnIndexes) => ForEachView(view => view.SetColumnWidth(width, columnIndexes));

	public int GetColumnWidth(int columnIndex) {
		if (!TryGetFirstView(out IFastGridView? view) || view is null) {
			return -1;
		}
		return view.GetColumnWidth(columnIndex);
	}

	public void AutoColumnWidth() => ForEachView(view => view.AutoColumnWidth());

	public void InvalidateAll() => ForEachView(view => view.InvalidateAll());

	public void InvalidateCell(int row, int column) => ForEachView(view => view.InvalidateModelCell(row, column));

	public void InvalidateRowHeader(int row) => ForEachView(view => view.InvalidateModelRowHeader(row));

	public void InvalidateColumnHeader(int column) => ForEachView(view => view.InvalidateModelColumnHeader(column));

	public void NotifyRefresh(NotifyRefreshParameter? parameter = null) => ForEachView(view => view.NotifyRefresh(parameter));

	public void NotifyColumnArrangeChanged() => ForEachView(view => view.NotifyColumnArrangeChanged());

	public void NotifyRowArrangeChanged() => ForEachView(view => view.NotifyRowArrangeChanged());

	public FastGridCellAddress CurrentSelectedCell {
		get => currentSelectedCell;
		set {
			FastGridCellAddress previous = currentSelectedCell;
			currentSelectedCell = value;
			if (previous != value) {
				OnSelectedCellChanged(value);
			}
		}
	}

	public void ApplyLayout() => ForEachView(view => view.ApplyLayout());

	public virtual void UpdateColumnHeaderHeight(int height) => ForEachView(view => view.SetColumnHeaderHeight(height));

	public virtual void UpdateRowHeaderWidth(int width) => ForEachView(view => view.SetRowHeaderWidth(width));

	public virtual int? GetColumnAutoPadding(int column) => null;

	public virtual int? GetColumnMinWidth(int column) => null;

	public virtual int? GetColumnMaxWidth(int column) => null;

	public virtual int? GetColumnDragMinWidth(int column) => null;

	public virtual int? GetColumnDragMaxWidth(int column) => null;

	public virtual IContextMenuCreator? GetContextMenu(IFastGridView grid, SelectionRect? selectionRect, FastGridCellAddress cell) => null;

	public virtual int GetRealRowIndex(int modelRow) => modelRow - FrozenRows.Count(x => x < modelRow);

	public virtual int GetModelRowIndex(int realRow) => realRow + FrozenRows.Count(x => x < realRow);

	public SelectionRect? GetSelectionRect() {
		if (!TryGetFirstView(out IFastGridView? view) || view is null) {
			return null;
		}
		return view.GetSelectionRect();
	}

	public virtual void OnSelectedCellChanged(FastGridCellAddress current) {
	}

	public virtual void HandleDoubleClickCell(IFastGridView view, FastGridCellAddress cell) {
	}

	public void OnInvalidatingFinished() {
		if (hasLoaded) {
			return;
		}
		hasLoaded = true;
		OnLoaded();
	}

	public virtual void OnLoaded() => Loaded?.Invoke();

	public virtual void OnColumnReorder(int startIndex, int targetIndex) {
	}

	public virtual void SelectionChanged(SelectionRect? selectionRect) => AfterSelectionChanged?.Invoke(this, selectionRect);

	public virtual bool HandleKeyDown(IFastGridView view, KeyEventArgs args) => false;

	public virtual void OnCellClicked(IFastGridView view, FastGridCellAddress cell) {
	}
}