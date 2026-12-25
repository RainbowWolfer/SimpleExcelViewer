using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FastWpfGrid;

public delegate void BeforeColumnReorder(FastGridControl sender, BeforeColumnReorderEventArgs args);
public delegate void ColumnReorder(FastGridControl sender, ColumnReorderEventArgs args);
public delegate void ContextMenuHandler(FastGridControl sender, ContextMenuHandlerArgs args);

public partial class FastGridControl {
	public static readonly object ToggleAllowFlexibleRowsCommand = new();
	public static readonly object SelectAllCommand = new();
	public static readonly object AdjustColumnSizesCommand = new();

	public event BeforeColumnReorder? BeforeColumnReorder;
	public event ColumnReorder? ColumnReorder;
	public event ContextMenuHandler? BeforeContextMenuHandler;
	public event Action<object, ColumnClickEventArgs>? ColumnHeaderClick;
	public event Action<object, RowClickEventArgs>? RowHeaderClick;
	public event EventHandler? ScrolledModelRows;
	public event EventHandler? ScrolledModelColumns;

	private ToolTip? _tooltip;
	private object? _tooltipTarget;
	private string? _tooltipText;
	private DispatcherTimer? _tooltipTimer;
	private readonly DispatcherTimer _dragTimer;
	private FastGridCellAddress _dragStartCell;
	private FastGridCellAddress? _rightMouseDownCell;
	private Point startDragPosition;
	private FastGridCellAddress _mouseOverCell;
	private bool _mouseOverCellIsTrimmed;
	private int? _mouseOverRow;
	private int? _mouseOverColumn;
	private int? _mouseOverRowHeader;
	private int? _mouseOverColumnHeader;

	private bool _mouseIsBehindBottom;
	private bool _mouseIsBehindTop;
	private bool _mouseIsBehindLeft;
	private bool _mouseIsBehindRight;

	private int? _resizingColumn;
	private Point? _resizingColumnOrigin;
	private int? _resizingColumnStartSize;
	private int? _lastResizingColumn;
	private DateTime _lastResizingColumnSet;
	private DateTime? _lastDblClickResize;
	private ColumnReorderAdorner? columnReorderAdorner;
	private double _touchRemainderX;
	private double _touchRemainderY;
	private double _touchScaleAccumulator = 1.0;

	internal ColumnReorderAdorner? ColumnReorderAdorner {
		get => columnReorderAdorner;
		set {
			value?.InvalidateVisual();
			columnReorderAdorner?.Detach();
			columnReorderAdorner = value;
		}
	}

	private static void SetContextMenuItemsCommandParameters(ContextMenu contextMenu, object parameter) {
		List<MenuItem> all = GetContextMenuChildren(contextMenu.Items);
		foreach (MenuItem item in all) {
			item.CommandParameter = parameter;
		}
	}

	private static List<MenuItem> GetContextMenuChildren(ItemCollection items) {
		List<MenuItem> result = [];
		foreach (MenuItem item in items.OfType<MenuItem>()) {
			result.Add(item);
			if (item.Items.Count > 0) {
				result.AddRange(GetContextMenuChildren(item.Items));
			}
		}
		return result;
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) {
		base.OnMouseLeftButtonDown(e);

		Point pt = e.GetPosition(Image);
		pt.X *= DpiDetector.DpiXKoef;
		pt.Y *= DpiDetector.DpiYKoef;
		FastGridCellAddress cell = GetCellAddress(pt);

		Model?.OnCellClicked(this, cell);

		using InvalidationContext ctx = CreateInvalidationContext();
		int? resizingColumn = GetResizingColumn(pt);
		if (resizingColumn != null) {
			Cursor = Cursors.SizeWE;
			_resizingColumn = resizingColumn;
			_resizingColumnOrigin = pt;
			_resizingColumnStartSize = _resizingColumn.Value < 0
				? RowHeaderWidth
				: _columnSizes.GetSizeByRealIndex(_resizingColumn.Value);
			CaptureMouse();
		}

		bool isHeaderClickHandled = false;
		if (_resizingColumn == null && cell.IsColumnHeader) {
			isHeaderClickHandled = OnModelColumnClick(_columnSizes.RealToModel(cell.Column!.Value));
		}
		if (cell.IsRowHeader) {
			isHeaderClickHandled = OnModelRowClick(_rowSizes.RealToModel(cell.Row!.Value));
		}

		if (!isHeaderClickHandled && ((_resizingColumn == null && cell.IsColumnHeader) || cell.IsRowHeader)
			&& (_lastDblClickResize == null || DateTime.Now - _lastDblClickResize.Value > TimeSpan.FromSeconds(1))) {
			if (ShiftPressed) {
				if (cell.IsColumnHeader) {
					SelectionRect? rect = GetCellRectColumns(cell, CurrentCell);
					if (rect != null) {
						Selection.SelectRect(rect);
					}
				} else {
					SelectionRect? rect = GetCellRectRows(CurrentCell, cell);
					if (rect != null) {
						Selection.SelectRect(rect);
					}
				}
				InvalidateAll();
			} else {
				if (cell.IsColumnHeader) {
					Selection.SelectColumn(cell.Column!.Value, _rowSizes.RealCount);
				} else {
					Selection.SelectRow(cell.Row!.Value, _columnSizes.RealCount);
				}

				SetCurrentCell(cell);
				InvalidateAll();

				_dragStartCell = cell;
				startDragPosition = pt;
				_dragTimer.IsEnabled = true;
				CaptureMouse();
			}
			OnChangeSelectedCells(true);
		}

		if (cell.IsCell) {
			if (ShiftPressed && CurrentCell.IsCell) {
				SelectRectInternal(CurrentCell, cell);
				InvalidateAll();
			} else {
				if (CurrentCell != cell) {
					SetCurrentCell(cell);
				}
				Selection.SelectCell(new SimpleCellAddress(cell));
				InvalidateAll();

				_dragStartCell = cell;
				startDragPosition = pt;
				_dragTimer.IsEnabled = true;
				CaptureMouse();
			}
			OnChangeSelectedCells(true);
		}
	}

	protected override void OnMouseDoubleClick(MouseButtonEventArgs e) {
		base.OnMouseDoubleClick(e);
		if (e.ChangedButton != MouseButton.Left) {
			return;
		}

		Point pt = e.GetPosition(Image);
		pt.X *= DpiDetector.DpiXKoef;
		pt.Y *= DpiDetector.DpiYKoef;
		int? resizingColumn = GetResizingColumn(pt);
		if (resizingColumn is int column) {
			_lastDblClickResize = DateTime.Now;
			_resizingColumn = null;
			_resizingColumnOrigin = null;
			_resizingColumnStartSize = null;
			ReleaseMouseCapture();
			if (column < 0) {
				FitRowHeaderWidth();
			} else {
				FitColumnWidth(column);
			}
			e.Handled = true;
			return;
		}

		if (_lastResizingColumn.HasValue && (DateTime.Now - _lastResizingColumnSet) < TimeSpan.FromSeconds(1)) {
			_lastDblClickResize = DateTime.Now;
		}

		FastGridCellAddress cell = GetCellAddress(pt);
		FastGridCellAddress cellModel = RealToModel(cell);
		if (cellModel.IsCell && IsModelCellInValidRange(cellModel)) {
			CellDoubleClick?.Invoke(this, cell);
			CellDoubleClickCommand?.Execute(cell);
			Model?.HandleDoubleClickCell(this, cell);
		}
	}

	private bool EnableColumnDragReorder() => Model?.EnableDragReorderColumn ?? false;

	private void DragTimer_Tick(object? sender, EventArgs e) {
		bool dragColumnHeaderReorder = _dragStartCell.IsColumnHeader && EnableColumnDragReorder();
		if (dragColumnHeaderReorder) {
			using InvalidationContext ctx = CreateInvalidationContext();
			if (_mouseIsBehindRight) {
				int newColumn = FirstVisibleColumnScrollIndex + 1;
				if (!_columnSizes.IsWholeInView(FirstVisibleColumnScrollIndex, _columnSizes.ScrollCount - 1, GridScrollAreaWidth)) {
					ScrollContent(FirstVisibleRowScrollIndex, newColumn);
					AdjustScrollBarPositions();
				}
			}
			if (_mouseIsBehindLeft) {
				int newColumn = FirstVisibleColumnScrollIndex - 1;
				if (newColumn >= 0) {
					ScrollContent(FirstVisibleRowScrollIndex, newColumn);
					AdjustScrollBarPositions();
				}
			}
		} else {
			bool isStartInFrozenRows = _dragStartCell.Row != null && _rowSizes.IsIndexFrozen(_dragStartCell.Row.Value);
			if (!isStartInFrozenRows) {
				using InvalidationContext ctx = CreateInvalidationContext();
				if (_mouseIsBehindBottom) {
					int newRow = FirstVisibleRowScrollIndex + 1;
					if (!_rowSizes.IsWholeInView(FirstVisibleRowScrollIndex, _rowSizes.ScrollCount - 1, GridScrollAreaHeight)) {
						ScrollContent(newRow, FirstVisibleColumnScrollIndex);
						AdjustScrollBarPositions();
					}
				}
				if (_mouseIsBehindTop) {
					int newRow = FirstVisibleRowScrollIndex - 1;
					if (newRow >= 0) {
						ScrollContent(newRow, FirstVisibleColumnScrollIndex);
						AdjustScrollBarPositions();
					}
				}
			}
			using (InvalidationContext ctx = CreateInvalidationContext()) {
				if (_mouseIsBehindRight) {
					int newColumn = FirstVisibleColumnScrollIndex + 1;
					if (!_columnSizes.IsWholeInView(FirstVisibleColumnScrollIndex, _columnSizes.ScrollCount - 1, GridScrollAreaWidth)) {
						ScrollContent(FirstVisibleRowScrollIndex, newColumn);
						AdjustScrollBarPositions();
					}
				}
				if (_mouseIsBehindLeft) {
					int newColumn = FirstVisibleColumnScrollIndex - 1;
					if (newColumn >= 0) {
						ScrollContent(FirstVisibleRowScrollIndex, newColumn);
						AdjustScrollBarPositions();
					}
				}
			}
			InvalidateAll();
		}
	}

	private void EscapeDragColumnReorder() {
		if (EnableColumnDragReorder() && ColumnReorderAdorner != null) {
			startDragPosition = default;
			ColumnReorderAdorner = null;
			_dragStartCell = new FastGridCellAddress();
			Cursor = null;
		}
	}

	private void ReleaseInteractionState() {
		bool resetCursor = !_dragStartCell.IsEmpty || columnReorderAdorner != null || _resizingColumn.HasValue;
		_dragStartCell = new FastGridCellAddress();
		_mouseIsBehindLeft = false;
		_mouseIsBehindRight = false;
		_mouseIsBehindTop = false;
		_mouseIsBehindBottom = false;
		_resizingColumn = null;
		_resizingColumnOrigin = null;
		_resizingColumnStartSize = null;
		_dragTimer.IsEnabled = false;
		HideTooltip();
		if (columnReorderAdorner != null) {
			columnReorderAdorner.Detach(immediate: true);
			columnReorderAdorner = null;
		}
		if (resetCursor) {
			Cursor = null;
		}
		if (IsMouseCaptured) {
			ReleaseMouseCapture();
		}
	}

	protected override void OnLostFocus(RoutedEventArgs e) {
		base.OnLostFocus(e);
		HandleMouseUp();
	}

	protected override void OnLostMouseCapture(MouseEventArgs e) {
		base.OnLostMouseCapture(e);
		HandleMouseUp();
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) {
		base.OnMouseLeftButtonUp(e);
		HandleMouseUp();
	}

	private void HandleMouseUp() {
		if (!_dragStartCell.IsEmpty) {
			if (ColumnReorderAdorner != null && EnableColumnDragReorder() && ColumnReorderAdorner.TargetIndex != -1) {
				int startIndex = _dragStartCell.Column!.Value;
				int targetIndex = ColumnReorderAdorner.TargetIndex;

				ColumnReorder?.Invoke(this, new ColumnReorderEventArgs(startIndex, targetIndex));
				Model?.OnColumnReorder(startIndex, targetIndex);
			}
			_dragStartCell = new FastGridCellAddress();
			_dragTimer.IsEnabled = false;
			ReleaseMouseCapture();
		}
		EscapeDragColumnReorder();
		if (_resizingColumn.HasValue) {
			_lastResizingColumnSet = DateTime.Now;
			_lastResizingColumn = _resizingColumn;
			_resizingColumn = null;
			_resizingColumnOrigin = null;
			_resizingColumnStartSize = null;
			ReleaseMouseCapture();
		}
	}

	protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) {
		base.OnMouseRightButtonDown(e);

		Point pt = e.GetPosition(Image);
		pt.X *= DpiDetector.DpiXKoef;
		pt.Y *= DpiDetector.DpiYKoef;
		FastGridCellAddress cell = GetCellAddress(pt);

		_rightMouseDownCell = cell;

		if (cell.IsRowHeader && Selection.Rect != null
			&& Selection.Rect.RectFrom.Row <= cell.Row!.Value
			&& Selection.Rect.RectTo.Row >= cell.Row.Value
			&& Selection.Rect.RectTo.Column - Selection.Rect.RectFrom.Column + 1 == _columnSizes.RealCount) {
			return;
		}

		if (cell.IsColumnHeader && Selection.Rect != null
			&& Selection.Rect.RectFrom.Column <= cell.Column!.Value
			&& Selection.Rect.RectTo.Column >= cell.Column.Value
			&& Selection.Rect.RectTo.Row - Selection.Rect.RectFrom.Row + 1 == _rowSizes.RealCount) {
			return;
		}

		using InvalidationContext ctx = CreateInvalidationContext();
		if (cell.IsRowHeader) {
			if (Selection.Rect == null ||
				cell.Row < Selection.Rect.RectFrom.Row ||
				cell.Row > Selection.Rect.RectTo.Row ||
				Selection.Rect.RectTo.Column - Selection.Rect.RectFrom.Column + 1 != _realColumnCount) {
				Selection.SelectRow(cell.Row!.Value, _realColumnCount);
				SetCurrentCell(cell);
				OnChangeSelectedCells(true);
			}
		} else if (cell.IsColumnHeader) {
			if (Selection.Rect == null ||
				cell.Column < Selection.Rect.RectFrom.Column ||
				cell.Column > Selection.Rect.RectTo.Column ||
				Selection.Rect.RectTo.Row - Selection.Rect.RectFrom.Row + 1 != _realRowCount) {
				Selection.SelectColumn(cell.Column!.Value, _realRowCount);
				SetCurrentCell(cell);
				OnChangeSelectedCells(true);
			}
		} else if (cell.IsCell) {
			if (Selection.Rect == null || !Selection.Rect.Contains(cell.Column!.Value, cell.Row!.Value)) {
				Selection.SelectCell(new SimpleCellAddress(cell));
				SetCurrentCell(cell);
				OnChangeSelectedCells(true);
			}
		}
		InvalidateAll();
	}

	protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) {
		base.OnMouseRightButtonUp(e);

		if (Model == null || _rightMouseDownCell is null) {
			return;
		}

		FastGridCellAddress cell = _rightMouseDownCell.Value;
		_rightMouseDownCell = null;

		if (cell.Row != null && (cell.Row.Value >= _realRowCount || cell.Row.Value < 0)) {
			return;
		}
		if (cell.Column != null && (cell.Column.Value >= _realColumnCount || cell.Column.Value < 0)) {
			return;
		}

		SelectionRect? selectionRect = GetSelectionRect();

		ContextMenuHandlerArgs args = new(selectionRect, cell, Model, e);
		BeforeContextMenuHandler?.Invoke(this, args);
		if (args.Handled) {
			return;
		}

		IContextMenuCreator? contextMenuModel = Model.GetContextMenu(this, selectionRect, RealToModel(cell));
		if (contextMenuModel != null && contextMenuModel.CanShow()) {
			ContextMenu menu = contextMenuModel.CreateContextMenu();
			SetContextMenuItemsCommandParameters(menu, new DataGridContextMenuItemArgs(Model, menu, e, selectionRect));
			if (menu.HasItems) {
				menu.IsOpen = true;
			}
		}
	}

	private bool OnModelColumnClick(int column) {
		if (column >= 0 && column < _modelColumnCount) {
			ColumnClickEventArgs args = new() {
				Grid = this,
				Column = column,
			};
			ColumnHeaderClick?.Invoke(this, args);
			return args.Handled;
		}
		return false;
	}

	private bool OnModelRowClick(int row) {
		if (row >= 0 && row < _modelRowCount) {
			RowClickEventArgs args = new() {
				Grid = this,
				Row = row,
			};
			RowHeaderClick?.Invoke(this, args);
			return args.Handled;
		}
		return false;
	}

	private void ImageMouseWheel(object sender, MouseWheelEventArgs e) {
		if (ControlPressed && !ShiftPressed) {
			// Ctrl + 滚轮：按正偶整数阶梯缩放字号（10 ~ 28），命中多 DPI 物理像素网格
			int next = Math.Clamp(CellFontSize + (e.Delta > 0 ? 2 : -2), 10, 28);
			if ((next & 1) != 0) {
				next++;
			}
			if (next != CellFontSize) {
				CellFontSize = next;
			}
			e.Handled = true;
			return;
		}
		if (ShiftPressed) {
			if (EnableHorizontalScroll) {
				double step = Math.Max(1, Hscroll.LargeChange / 2);
				Hscroll.Value = Math.Clamp(Hscroll.Value + (e.Delta < 0 ? step : -step), 0, Hscroll.Maximum);
				ScrollChanged();
			}
		} else if (EnableVerticalScroll) {
			double step = Math.Max(1, Vscroll.LargeChange / 2);
			Vscroll.Value = Math.Clamp(Vscroll.Value + (e.Delta < 0 ? step : -step), 0, Vscroll.Maximum);
			ScrollChanged();
		}
	}

	// 触屏平移 + 惯性滚动 + 双指捏合缩放字号（Surface Pro 等触屏设备原生支持）
	protected override void OnManipulationStarting(ManipulationStartingEventArgs e) {
		e.ManipulationContainer = this;
		e.Mode = ManipulationModes.Translate | ManipulationModes.Scale;
		_touchRemainderX = 0;
		_touchRemainderY = 0;
		_touchScaleAccumulator = 1.0;
		e.Handled = true;
	}

	protected override void OnManipulationDelta(ManipulationDeltaEventArgs e) {
		double scaleFactor = (e.DeltaManipulation.Scale.X + e.DeltaManipulation.Scale.Y) * 0.5;
		if (Math.Abs(scaleFactor - 1.0) > 0.005) {
			_touchScaleAccumulator *= scaleFactor;
			if (_touchScaleAccumulator >= 1.16 || _touchScaleAccumulator <= 0.86) {
				int next = Math.Clamp(CellFontSize + (_touchScaleAccumulator > 1 ? 2 : -2), 10, 28);
				if ((next & 1) != 0) {
					next++;
				}
				_touchScaleAccumulator = 1.0;
				if (next != CellFontSize) {
					CellFontSize = next;
				}
			}
		}

		Vector t = e.DeltaManipulation.Translation;
		_touchRemainderY -= t.Y * DpiDetector.DpiYKoef;
		_touchRemainderX -= t.X * DpiDetector.DpiXKoef;

		int rowHeight = Math.Max(12, _rowSizes.DefaultSize);
		int colWidth = Math.Max(24, _columnSizes.DefaultSize);
		int dRows = (int)(_touchRemainderY / rowHeight);
		int dCols = (int)(_touchRemainderX / colWidth);
		if (dRows != 0 || dCols != 0) {
			_touchRemainderY -= dRows * rowHeight;
			_touchRemainderX -= dCols * colWidth;
			if (dRows != 0 && EnableVerticalScroll) {
				Vscroll.Value = Math.Clamp(Vscroll.Value + dRows, 0, Vscroll.Maximum);
			}
			if (dCols != 0 && EnableHorizontalScroll) {
				Hscroll.Value = Math.Clamp(Hscroll.Value + dCols, 0, Hscroll.Maximum);
			}
			ScrollChanged();
		}
		e.Handled = true;
	}

	protected override void OnManipulationInertiaStarting(ManipulationInertiaStartingEventArgs e) {
		e.TranslationBehavior.DesiredDeceleration = 10.0 * 96.0 / (1000.0 * 1000.0);
		e.Handled = true;
	}

	public double GetVerticalScrollValue() => Vscroll.Value;

	public void SetVerticalScrollValue(double value) {
		Vscroll.Value = value;
		ScrollChanged();
	}

	public double GetHorizontalScrollValue() => Hscroll.Value;

	public void SetHorizontalScrollValue(double value) {
		Hscroll.Value = value;
		ScrollChanged();
	}

	private static bool ControlPressed => (Keyboard.Modifiers & ModifierKeys.Control) != 0;

	private static bool ShiftPressed => (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

	public bool HandleCursorMove(KeyEventArgs e) {
		int frozenRowCount = _rowSizes.FrozenCount;
		if (e.Key == Key.Up && ControlPressed) {
			return MoveCurrentCell(frozenRowCount, CurrentCell.Column, e);
		}
		if (e.Key == Key.Down && ControlPressed) {
			return MoveCurrentCell(_realRowCount - 1, CurrentCell.Column, e);
		}
		if (e.Key == Key.Left && ControlPressed) {
			return MoveCurrentCell(CurrentCell.Row, 0, e);
		}
		if (e.Key == Key.Right && ControlPressed) {
			return MoveCurrentCell(CurrentCell.Row, _realColumnCount - 1, e);
		}
		if (e.Key == Key.Up) {
			return MoveCurrentCell(CurrentCell.Row - 1, CurrentCell.Column, e);
		}
		if (e.Key == Key.Down) {
			return MoveCurrentCell(CurrentCell.Row + 1, CurrentCell.Column, e);
		}
		if (e.Key == Key.Left) {
			return MoveCurrentCell(CurrentCell.Row, CurrentCell.Column - 1, e);
		}
		if (e.Key == Key.Right) {
			return MoveCurrentCell(CurrentCell.Row, CurrentCell.Column + 1, e);
		}
		if (e.Key == Key.Home && ControlPressed) {
			return MoveCurrentCell(frozenRowCount, 0, e);
		}
		if (e.Key == Key.End && ControlPressed) {
			return MoveCurrentCell(_realRowCount - 1, _realColumnCount - 1, e);
		}
		if (e.Key == Key.PageDown && ControlPressed) {
			return MoveCurrentCell(_realRowCount - 1, CurrentCell.Column, e);
		}
		if (e.Key == Key.PageUp && ControlPressed) {
			return MoveCurrentCell(frozenRowCount, CurrentCell.Column, e);
		}
		if (e.Key == Key.Home) {
			return MoveCurrentCell(CurrentCell.Row, 0, e);
		}
		if (e.Key == Key.End) {
			return MoveCurrentCell(CurrentCell.Row, _realColumnCount - 1, e);
		}
		if (e.Key == Key.PageDown) {
			return MoveCurrentCell(CurrentCell.Row + VisibleRowCount, CurrentCell.Column, e);
		}
		if (e.Key == Key.PageUp) {
			return MoveCurrentCell(CurrentCell.Row - VisibleRowCount, CurrentCell.Column, e);
		}
		if (e.Key is Key.Enter or Key.Return) {
			return MoveCurrentCell(CurrentCell.Row + 1, CurrentCell.Column, e);
		}
		if (e.Key == Key.Tab) {
			return MoveCurrentCell(CurrentCell.Row, CurrentCell.Column + 1, e);
		}
		return false;
	}

	private void ImageKeyDown(object sender, KeyEventArgs e) {
		using InvalidationContext ctx = CreateInvalidationContext();

		bool handled = Model?.HandleKeyDown(this, e) ?? false;
		if (handled) {
			e.Handled = true;
			return;
		}

		HandleCursorMove(e);

		if (e.Key == Key.A && ControlPressed && AllowSelectAll) {
			SelectAll();
			e.Handled = true;
		}

		if (e.Key == Key.Escape) {
			if (ColumnReorderAdorner != null) {
				EscapeDragColumnReorder();
				e.Handled = true;
			} else if (AllowEscapeToDeselect && Selection.HasSelection()) {
				Selection.Clear();
				CurrentCell = FastGridCellAddress.Empty;
				OnChangeSelectedCells(true);
				e.Handled = true;
			}
			_dragStartCell = FastGridCellAddress.Empty;
		}

		if (e.Key == Key.C && ControlPressed) {
			CopyCurrentCells(includeHeaders: ShiftPressed);
			e.Handled = true;
		}
	}

	private void ImageMouseDown(object sender, MouseButtonEventArgs e) => Keyboard.Focus(Image);

	private FastGridCellAddress SnapColumnReorderPastEnd(Point pt, FastGridCellAddress cell) {
		if (_columnSizes.RealCount <= 0) {
			return cell;
		}
		int last = _columnSizes.RealCount - 1;
		Rect header = GetColumnHeaderRect(last).ToRect();
		if (pt.X < header.X + header.Width) {
			return cell;
		}
		return new FastGridCellAddress(null, last);
	}

	protected override void OnMouseMove(MouseEventArgs e) {
		base.OnMouseMove(e);
		using (InvalidationContext ctx = CreateInvalidationContext()) {
			Point pt = e.GetPosition(Image);
			pt.X *= DpiDetector.DpiXKoef;
			pt.Y *= DpiDetector.DpiYKoef;

			int frozenRowsHeight = _rowSizes.GetAllFrozenHeight() + ColumnHeaderHeight;
			_mouseIsBehindLeft = pt.X < RowHeaderWidth;
			_mouseIsBehindRight = pt.X > Image.ActualWidth * DpiDetector.DpiXKoef;
			_mouseIsBehindTop = pt.Y < frozenRowsHeight;
			_mouseIsBehindBottom = pt.Y > Image.ActualHeight * DpiDetector.DpiYKoef;

			FastGridCellAddress cell = GetCellAddress(pt);

			bool reachMinimumMoveDistance = (startDragPosition - pt).Length > 10;
			bool draggingColumnToReorder = _dragStartCell.IsColumnHeader && EnableColumnDragReorder() && reachMinimumMoveDistance && IsModelCellInValidRange(_dragStartCell);
			if (draggingColumnToReorder) {
				cell = SnapColumnReorderPastEnd(pt, cell);
			}

			bool dragColumnReorderCanceled = false;
			if (draggingColumnToReorder && _dragStartCell.Column != null && cell.Column != null) {
				int startIndex = _dragStartCell.Column.Value;
				int targetIndex = ColumnReorderAdorner.GetTargetIndex(this, pt, cell.Column.Value);

				BeforeColumnReorderEventArgs before = new(startIndex, targetIndex);
				BeforeColumnReorder?.Invoke(this, before);
				if (before.Cancel) {
					dragColumnReorderCanceled = true;
				}
			}

			if (_resizingColumn.HasValue) {
				int newSize = _resizingColumnStartSize!.Value + (int)Math.Round(pt.X - _resizingColumnOrigin!.Value.X);
				if (_resizingColumn.Value < 0) {
					int logical = LogicalPixels(newSize);
					int floor = Math.Max(1, OrDefault(RowHeaderDragMinWidth, FastGridConfig.DefaultMinWidth));
					int ceiling = OrDefault(RowHeaderDragMaxWidth, FastGridConfig.DefaultMaxWidth);
					RowHeaderWidth = ClampSize(logical, floor, ceiling);
				} else {
					int floor = DevicePixels(FastGridConfig.DefaultMinWidth);
					int ceiling = DevicePixels(FastGridConfig.DefaultMaxWidth);
					int modelColumn = -1;
					if (_model != null) {
						modelColumn = _columnSizes.RealToModel(_resizingColumn.Value);
						if (modelColumn >= 0) {
							floor = DevicePixels(OrDefault(_model.GetColumnDragMinWidth(modelColumn), FastGridConfig.DefaultMinWidth));
							ceiling = DevicePixels(OrDefault(_model.GetColumnDragMaxWidth(modelColumn), FastGridConfig.DefaultMaxWidth));
						}
					}
					int sized = ClampSize(newSize, floor, ceiling);
					_columnSizes.Resize(_resizingColumn.Value, sized);
					RememberColumnWidth(modelColumn, LogicalPixels(sized));
				}
				AdjustScrollbars();
				InvalidateAll();
			} else {
				if (draggingColumnToReorder) {
					Cursor = dragColumnReorderCanceled ? Cursors.No : ColumnReorderDragCursor;
				} else {
					Cursor = GetResizingColumn(pt) != null ? Cursors.SizeWE : null;
				}
			}

			bool isCell = _dragStartCell.IsCell && cell.IsCell;
			bool isRowHeader = _dragStartCell.IsRowHeader && cell.Row.HasValue;
			bool isColumnHeader = _dragStartCell.IsColumnHeader && cell.Column.HasValue;
			if (isCell || isRowHeader || (!draggingColumnToReorder && isColumnHeader)) {
				if (isCell) {
					SelectRectInternal(_dragStartCell, cell);
					OnChangeSelectedCells(true);
					InvalidateAll();
				} else if (isRowHeader) {
					SelectionRect? rect = GetCellRectRows(_dragStartCell, cell);
					if (rect != null) {
						Selection.SelectRect(rect);
						OnChangeSelectedCells(true);
						InvalidateAll();
					}
				} else if (isColumnHeader) {
					SelectionRect? rect = GetCellRectColumns(_dragStartCell, cell);
					if (rect != null) {
						Selection.SelectRect(rect);
						OnChangeSelectedCells(true);
						InvalidateAll();
					}
				}
			}

			if (draggingColumnToReorder && !dragColumnReorderCanceled) {
				SetCurrentCell(_dragStartCell);
				ColumnReorderAdorner = new ColumnReorderAdorner(this, _dragStartCell, cell);
			}

			SetHoverRow(cell.IsCell ? cell.Row!.Value : null);
			SetHoverColumn(cell.IsCell ? cell.Column!.Value : null);
			SetHoverRowHeader(cell.IsRowHeader ? cell.Row!.Value : null);
			SetHoverColumnHeader(cell.IsColumnHeader ? cell.Column!.Value : null);
			SetHoverCell(cell);
		}

		HandleMouseMoveTooltip();
	}

	private void HandleMouseMoveTooltip() {
		if (TryGetCell(_mouseOverCell, out FastGridCell modelCell) && modelCell.HasContent) {
			if (modelCell.ToolTipVisibility == TooltipVisibilityMode.Always || _mouseOverCellIsTrimmed) {
				string? tooltip = modelCell.ToolTipText;
				if (!string.IsNullOrEmpty(tooltip)) {
					ShowTooltip(_mouseOverCell, tooltip);
					return;
				}
			}
		}
		HideTooltip();
	}

	private void HideTooltip() {
		if (_tooltip != null && _tooltip.IsOpen) {
			_tooltip.IsOpen = false;
		}
		_tooltipTarget = null;
		_tooltipTimer?.IsEnabled = false;
	}

	private void ShowTooltip(object tooltipTarget, string text) {
		if (Equals(tooltipTarget, _tooltipTarget) && _tooltipText == text) {
			return;
		}

		HideTooltip();

		_tooltip ??= new ToolTip();
		if (_tooltipTimer == null) {
			_tooltipTimer = new DispatcherTimer {
				Interval = TimeSpan.FromSeconds(0.5),
			};
			_tooltipTimer.Tick += TooltipTimer_Tick;
		}

		_tooltipText = text;
		_tooltipTarget = tooltipTarget;
		_tooltip.Content = text;
		_tooltipTimer.IsEnabled = true;
	}

	private void TooltipTimer_Tick(object? sender, EventArgs e) {
		if (_tooltip != null) {
			_tooltip.IsOpen = true;
		}
		if (_tooltipTimer != null) {
			_tooltipTimer.IsEnabled = false;
		}
	}

	protected override void OnMouseLeave(MouseEventArgs e) {
		base.OnMouseLeave(e);
		using InvalidationContext ctx = CreateInvalidationContext();
		SetHoverRow(null);
		SetHoverColumn(null);
		SetHoverRowHeader(null);
		SetHoverColumnHeader(null);
	}

	public void HandleCommand(FastGridCellAddress address, object commandParameter) {
		bool handled = false;
		if (Model != null) {
			FastGridCellAddress addressModel = RealToModel(address);
			Model.HandleCommand(this, addressModel, commandParameter, ref handled);
		}
		if (handled) {
			return;
		}

		if (commandParameter == ToggleAllowFlexibleRowsCommand) {
			AllowFlexibleRows = !AllowFlexibleRows;
		} else if (commandParameter == SelectAllCommand) {
			DoSelectAll();
		} else if (commandParameter == AdjustColumnSizesCommand) {
			RecountColumnWidths();
			ApplyLayout();
			AdjustScrollbars();
			FixScrollPosition();
			InvalidateAll();
		}
	}

	public void SelectAll() => HandleCommand(FastGridCellAddress.Empty, SelectAllCommand);

	private void DoSelectAll() {
		if (_realColumnCount <= 0 || _realRowCount <= _rowSizes.FrozenCount) {
			return;
		}
		Selection.SelectRect(new SelectionRect(
			new SimpleCellAddress(0, _rowSizes.FrozenCount),
			new SimpleCellAddress(_columnSizes.RealCount - 1, _rowSizes.RealCount - 1)
		));

		SetCurrentCell(new FastGridCellAddress(_rowSizes.FrozenCount, 0));
		InvalidateAll();
		OnChangeSelectedCells(true);
	}

	private void ImageMouseLeave(object sender, MouseEventArgs e) => HideTooltip();

	private void OnScrolledModelRows() => ScrolledModelRows?.Invoke(this, EventArgs.Empty);

	private void OnScrolledModelColumns() => ScrolledModelColumns?.Invoke(this, EventArgs.Empty);
}