using System;
using System.Windows;
using System.Windows.Input;

namespace FastWpfGrid;

public partial class FastGridControl {
	public event EventHandler<SelectionChangedEventArgs>? SelectedCellsChanged;

	public ICommand? SelectedCellChangedCommand {
		get => (ICommand?)GetValue(SelectedCellChangedCommandProperty);
		set => SetValue(SelectedCellChangedCommandProperty, value);
	}

	public static readonly DependencyProperty SelectedCellChangedCommandProperty = DependencyProperty.Register(
		nameof(SelectedCellChangedCommand),
		typeof(ICommand),
		typeof(FastGridControl),
		new PropertyMetadata(null)
	);

	public bool AllowEscapeToDeselect {
		get => (bool)GetValue(AllowEscapeToDeselectProperty);
		set => SetValue(AllowEscapeToDeselectProperty, value);
	}

	public static readonly DependencyProperty AllowEscapeToDeselectProperty = DependencyProperty.Register(
		nameof(AllowEscapeToDeselect),
		typeof(bool),
		typeof(FastGridControl),
		new PropertyMetadata(true)
	);

	public bool CanSelect {
		get => (bool)GetValue(CanSelectProperty);
		set => SetValue(CanSelectProperty, value);
	}

	public static readonly DependencyProperty CanSelectProperty = DependencyProperty.Register(
		nameof(CanSelect),
		typeof(bool),
		typeof(FastGridControl),
		new PropertyMetadata(true, OnCanSelectChanged)
	);

	private static void OnCanSelectChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
		if (d is FastGridControl view) {
			view.Selection.CanSelect = (bool)e.NewValue;
		}
	}

	internal SelectionModel Selection { get; } = new SelectionModel();

	private void SelectRectInternal(FastGridCellAddress start, FastGridCellAddress target) {
		bool isStartInFrozenRows = start.Row == null || _rowSizes.IsIndexFrozen(start.Row.Value);
		int frozenCount = _rowSizes.FrozenCount;

		SelectionRect? rect = GetCellRect(start, target);
		if (rect is null) {
			return;
		}

		if (isStartInFrozenRows) {
			if (rect.RectTo.Row >= frozenCount) {
				rect.RectTo = new SimpleCellAddress(rect.RectTo.Column, frozenCount - 1);
			}
		} else if (rect.RectFrom.Row < frozenCount) {
			int row = FirstVisibleRowScrollIndex + frozenCount - 1;
			target = new FastGridCellAddress(row, target.Column);
			rect = GetCellRect(start, target);
			if (rect is null) {
				return;
			}
			rect.RectFrom = new SimpleCellAddress(rect.RectFrom.Column, Math.Max(row + 1, frozenCount));
		}

		Selection.SelectRect(rect);
	}

	private void ClearSelectedCells() => Selection.Clear();

	private void OnChangeSelectedCells(bool isInvokedByUser) {
		SelectedCellsChanged?.Invoke(this, new SelectionChangedEventArgs { IsInvokedByUser = isInvokedByUser });
		SelectedCellChangedCommand?.Execute(CurrentCell);
		if (Model != null) {
			Model.CurrentSelectedCell = RealToModel(CurrentCell);
			Model.SelectionChanged(GetModelSelectionRect());
		}
	}

	private SelectionRect? GetModelSelectionRect() {
		SelectionRect? realRect = GetSelectionRect();
		if (realRect == null) {
			return null;
		}
		int fromRow = _rowSizes.RealToModel(realRect.RectFrom.Row);
		int fromCol = _columnSizes.RealToModel(realRect.RectFrom.Column);
		int toRow = _rowSizes.RealToModel(realRect.RectTo.Row);
		int toCol = _columnSizes.RealToModel(realRect.RectTo.Column);
		return new SelectionRect(
			new SimpleCellAddress(Math.Min(fromCol, toCol), Math.Min(fromRow, toRow)),
			new SimpleCellAddress(Math.Max(fromCol, toCol), Math.Max(fromRow, toRow))
		);
	}

	public void SelectCell(int? row, int? column) {
		int? realRow = row.HasValue ? _rowSizes.ModelToReal(row.Value) : null;
		int? realCol = column.HasValue ? _columnSizes.ModelToReal(column.Value) : null;
		if (realRow < 0) {
			realRow = null;
		}
		if (realCol < 0) {
			realCol = null;
		}

		FastGridCellAddress cell = new(realRow, realCol);
		Selection.Clear();
		if (realRow == null && realCol == null) {
		} else if (realRow == null) {
			Selection.SelectColumn(realCol!.Value, _rowSizes.RealCount);
		} else if (realCol == null) {
			Selection.SelectRow(realRow.Value, _columnSizes.RealCount);
		} else {
			Selection.SelectCell(new SimpleCellAddress(cell));
		}

		InvalidateAll();
		SetCurrentCell(cell);
		OnChangeSelectedCells(true);
		ScrollCurrentCellIntoView();
	}

	public void SelectRect(SelectionRect? rect) {
		Selection.Clear();
		if (rect != null) {
			Selection.SelectRect(rect);
			SetCurrentCell(rect.GetFirstCell());
		} else {
			SetCurrentCell(FastGridCellAddress.Empty);
		}
		OnChangeSelectedCells(true);
		ScrollCurrentCellIntoView();
		InvalidateAll();
	}

	public void BringIntoView(SimpleCellAddress cell) {
		int realRow = _rowSizes.ModelToReal(cell.Row);
		int realCol = _columnSizes.ModelToReal(cell.Column);
		if (realRow >= 0 && realCol >= 0) {
			ScrollIntoView(new FastGridCellAddress(realRow, realCol));
			InvalidateAll();
		}
	}
}