using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FastWpfGrid;

public partial class FastGridControl : UserControl, IFastGridView, IDisposable {
	public delegate void ExceptionHandler(FastGridControl sender, FastWpfGridExceptionType type, Exception exception);

	public event ExceptionHandler? ExceptionHandling;

	private IFastGridModel? _model;
	private bool _applyingLayout;
	private int _hostRowHeaderWidthLogical = 60;

	private FastGridCellAddress _currentCell;
	private readonly Dictionary<Tuple<bool, bool>, GlyphFont> _glyphFonts = [];
	private int _rowHeightReserve = 5;
	private int? _autoHeaderLogical;
	private WriteableBitmap? _drawBuffer;

	private bool hasDisposed = false;

	public FrameworkElement Control => this;

	public FastGridControl() {
		InitializeComponent();
		SyncImageGridBackground();
		ApplySystemFont();
		RecalculateDefaultCellSize();
		_dragTimer = new DispatcherTimer(DispatcherPriority.Normal) {
			IsEnabled = false,
			Interval = TimeSpan.FromSeconds(0.05),
		};
		_dragTimer.Tick += DragTimer_Tick;
		Unloaded += OnControlUnloaded;
	}

	private void OnControlUnloaded(object sender, RoutedEventArgs e) {
		if (hasDisposed) {
			return;
		}
		ReleaseInteractionState();
	}

	internal GlyphFont GetFont(bool isBold, bool isItalic) {
		Tuple<bool, bool> key = Tuple.Create(isBold, isItalic);
		if (!_glyphFonts.TryGetValue(key, out GlyphFont? font)) {
			font = LetterGlyphTool.GetFont(new PortableFontDesc(CellFontName, CellFontSize, isBold, isItalic, UseClearType));
			_glyphFonts[key] = font;
		}
		return font;
	}

	public void ClearCaches() => _glyphFonts.Clear();

	public int GetTextWidth(string text, bool isBold, bool isItalic) => GetFont(isBold, isItalic).GetTextWidth(text.AsSpan());

	private void RecalculateDefaultCellSize() {
		ClearCaches();
		int rowHeight = GetFont(false, false).TextHeight + (CellPaddingVertical * 2) + 2 + RowHeightReserve;
		if (rowHeight < 1) {
			rowHeight = 1;
		}

		int columnWidth = MinColumnWidthOverride ?? (rowHeight * 4);
		if (columnWidth < 1) {
			columnWidth = rowHeight * 4;
		}

		_rowSizes.DefaultSize = rowHeight;
		_columnSizes.DefaultSize = columnWidth;
		ApplyAutoColumnHeaderHeight();

		InvalidateAll();
	}

	private void ApplyAutoColumnHeaderHeight() {
		if (IsColumnHeaderHeightUserSet()) {
			return;
		}

		GlyphFont regular = GetFont(false, false);
		GlyphFont bold = GetFont(true, false);
		int text = Math.Max(regular.TextHeight, bold.TextHeight);
		int line = Math.Max(regular.LineHeight, bold.LineHeight);
		int pad = CellPaddingVertical;
		int fromFont = text + (pad * 2) + 2;
		int fromGlyph = line - 1 + (pad * 2);
		int device = Math.Max(fromFont, fromGlyph);
		if (device < 1) {
			device = 1;
		}

		double scale = DpiDetector.DpiYKoef;
		if (scale <= 0) {
			scale = 1;
		}

		int logical = LogicalSize(device, scale);
		int actual = ScaleLogicalToDevice(logical, scale);
		if (ColumnHeaderHeight == actual) {
			return;
		}

		_autoHeaderLogical = logical;
		ColumnHeaderHeight = logical;
	}

	private bool IsColumnHeaderHeightUserSet() {
		object local = ReadLocalValue(ColumnHeaderHeightProperty);
		if (local == DependencyProperty.UnsetValue) {
			return false;
		}
		return local is not int value || value != _autoHeaderLogical;
	}

	private void FitRowHeaderWidth() {
		if (_model == null || _modelRowCount <= 0) {
			return;
		}

		int content = Wider(0, _model.GetGridHeader(this));
		content = Math.Max(content, MeasureWidestRow(row => _model.GetRowHeader(this, row)));
		int logical = LogicalPixels(content) + (RowHeaderAutoPadding * 2);
		RowHeaderWidth = ClampSize(
			logical,
			OrDefault(RowHeaderAutoMinWidth, FastGridConfig.DefaultMinWidth),
			OrDefault(RowHeaderAutoMaxWidth, FastGridConfig.DefaultMaxWidth)
		);
		AdjustScrollbars();
	}

	private void FitColumnWidth(int realIndex) {
		if (_model == null || _modelColumnCount <= 0) {
			return;
		}

		int modelColumn = _columnSizes.RealToModel(realIndex);
		if (modelColumn < 0 || modelColumn >= _modelColumnCount) {
			return;
		}

		int content = Wider(0, _model.GetColumnHeader(this, modelColumn));
		content = Math.Max(content, MeasureWidestRow(row => _model.GetCell(this, row, modelColumn)));
		_columnSizes.Resize(realIndex, ColumnWidthFromContent(modelColumn, content));
		RememberColumnWidth(modelColumn, LogicalPixels(_columnSizes.GetSizeByModelIndex(modelColumn)));
		AdjustScrollbars();
		_isInvalidatedAll = true;
		_isInvalidated = true;
		RenderGrid();
	}

	private int MeasureWidestRow(Func<int, FastGridCell> cellForModelRow) {
		int width = 0;
		if (_modelRowCount <= 256) {
			for (int row = 0; row < _modelRowCount; row++) {
				width = Wider(width, cellForModelRow(row));
			}
			return width;
		}

		width = Wider(width, cellForModelRow(0));
		width = Wider(width, cellForModelRow(_modelRowCount - 1));
		for (int row = 0; row < _rowSizes.FrozenCount; row++) {
			int modelRow = _rowSizes.RealToModel(row);
			if (modelRow >= 0 && modelRow < _modelRowCount) {
				width = Wider(width, cellForModelRow(modelRow));
			}
		}

		int start = FirstVisibleRowScrollIndex + _rowSizes.FrozenCount;
		int end = Math.Min(_realRowCount, start + VisibleRowCount);
		for (int row = start; row < end; row++) {
			int modelRow = _rowSizes.RealToModel(row);
			if (modelRow >= 0 && modelRow < _modelRowCount) {
				width = Wider(width, cellForModelRow(modelRow));
			}
		}

		return width;
	}

	private int ColumnWidthFromContent(int modelColumn, int content) {
		int padding = DevicePixels(OrDefault(_model?.GetColumnAutoPadding(modelColumn), FastGridConfig.DefaultAutoPadding));
		int width = content + (padding * 2);
		int min = DevicePixels(OrDefault(_model?.GetColumnMinWidth(modelColumn), FastGridConfig.DefaultMinWidth));
		int max = DevicePixels(OrDefault(_model?.GetColumnMaxWidth(modelColumn), FastGridConfig.DefaultMaxWidth));
		return ClampSize(width, min, max);
	}

	private int Wider(int width, in FastGridCell cell) {
		int content = GetCellContentWidth(in cell);
		return content > width ? content : width;
	}

	private static double DeviceScale() {
		double scale = DpiDetector.DpiXKoef;
		return scale <= 0 ? 1 : scale;
	}

	private static int DevicePixels(int logical) => ScaleLogicalToDevice(logical, DeviceScale());

	private static int LogicalPixels(int device) => (int)Math.Round(device / DeviceScale());

	private static int ClampSize(int size, int min, int max) {
		if (min < 0) {
			min = 0;
		}
		if (size < min) {
			size = min;
		}
		if (max >= min && size > max) {
			size = max;
		}
		return size;
	}

	private static int OrDefault(int? value, int fallback) => value ?? fallback;

	private void ScrollChanged() {
		int rowIndex = (int)Math.Round(Vscroll.Value);
		int columnIndex = (int)Math.Round(Hscroll.Value);
		int rowMaximum = (int)Math.Round(Vscroll.Maximum);
		int columnMaximum = (int)Math.Round(Hscroll.Maximum);
		if (rowIndex > rowMaximum) {
			rowIndex = Math.Max(0, rowMaximum);
		}
		if (columnIndex > columnMaximum) {
			columnIndex = Math.Max(0, columnMaximum);
		}

		ScrollContent(rowIndex, columnIndex);
	}

	public Color GetAlternateBackground(int row) => _alternatingColors[row % _alternatingColors.Length];

	private void HScroll_Scroll(object sender, ScrollEventArgs e) => ScrollChanged();

	private void VScroll_Scroll(object sender, ScrollEventArgs e) => ScrollChanged();

	private void OnModelPropertyChanged() {
		_model?.DetachView(this);
		_model = Model;
		if (hasDisposed) {
			return;
		}
		_model?.AttachView(this);
		NotifyRefresh();
	}

	public int GridScrollAreaWidth {
		get {
			if (_drawBuffer == null) {
				return 1;
			}
			return _drawBuffer.PixelWidth - RowHeaderWidth - FrozenWidth;
		}
	}

	public int GridScrollAreaHeight {
		get {
			if (_drawBuffer == null) {
				return 1;
			}
			return _drawBuffer.PixelHeight - ColumnHeaderHeight - FrozenHeight;
		}
	}

	private static double ComputeEffectiveViewportSize(double naturalViewport, double maximum, double controlSpanLogical, double minThumbLogical = 44.0) {
		double clampedNatural = Math.Max(1.0, naturalViewport);
		if (maximum <= 0 || double.IsNaN(controlSpanLogical) || controlSpanLogical <= 0) {
			return clampedNatural;
		}

		// 扣除两端各 16 DIP 的箭头按钮后，反推保证 WPF Track 分配不小于 minThumbLogical 滑块长度所需的最小 ViewportSize
		double trackSpan = Math.Max(minThumbLogical + 16.0, controlSpanLogical - 32.0);
		double minViewport = (maximum * minThumbLogical) / (trackSpan - minThumbLogical);
		return Math.Max(clampedNatural, minViewport);
	}

	private void AdjustScrollbars() {
		Hscroll.Minimum = 0;
		Hscroll.Maximum = GetScrollMaximum(_columnSizes, GridScrollAreaWidth);
		Hscroll.ViewportSize = ComputeEffectiveViewportSize(VisibleColumnCount, Hscroll.Maximum, ActualWidth);
		Hscroll.SmallChange = 1;
		Hscroll.LargeChange = 3;
		Hscroll.Visibility = Hscroll.Maximum > 0 ? Visibility.Visible : Visibility.Collapsed;

		Vscroll.Minimum = 0;
		if (AllowFlexibleRows) {
			Vscroll.Maximum = Math.Max(0, _rowSizes.ScrollCount - 1);
		} else {
			Vscroll.Maximum = GetScrollMaximum(_rowSizes, GridScrollAreaHeight);
		}
		Vscroll.ViewportSize = ComputeEffectiveViewportSize(VisibleRowCount, Vscroll.Maximum, ActualHeight);
		Vscroll.SmallChange = 1;
		Vscroll.LargeChange = 10;
		Vscroll.Visibility = Vscroll.Maximum > 0 ? Visibility.Visible : Visibility.Collapsed;

		if (Hscroll.Visibility == Visibility.Visible && Vscroll.Visibility == Visibility.Visible) {
			Grid.SetColumnSpan(ImageGrid, 1);
			Grid.SetRowSpan(ImageGrid, 1);
		} else if (Hscroll.Visibility == Visibility.Visible && Vscroll.Visibility == Visibility.Collapsed) {
			Grid.SetColumnSpan(ImageGrid, 2);
			Grid.SetRowSpan(ImageGrid, 1);
		} else if (Hscroll.Visibility == Visibility.Collapsed && Vscroll.Visibility == Visibility.Visible) {
			Grid.SetColumnSpan(ImageGrid, 1);
			Grid.SetRowSpan(ImageGrid, 2);
		} else {
			Grid.SetColumnSpan(ImageGrid, 2);
			Grid.SetRowSpan(ImageGrid, 2);
		}

		BringScrollIndexIntoRange();
	}

	private void BringScrollIndexIntoRange() {
		int columnMaximum = Math.Max(0, (int)Math.Round(Hscroll.Maximum));
		int rowMaximum = Math.Max(0, (int)Math.Round(Vscroll.Maximum));

		bool changed = false;
		if (FirstVisibleColumnScrollIndex > columnMaximum) {
			FirstVisibleColumnScrollIndex = columnMaximum;
			changed = true;
		}
		if (FirstVisibleRowScrollIndex > rowMaximum) {
			FirstVisibleRowScrollIndex = rowMaximum;
			changed = true;
		}
		if (changed) {
			InvalidateAll();
		}

		RememberScroll();

		if (Hscroll.Value != FirstVisibleColumnScrollIndex) {
			Hscroll.Value = FirstVisibleColumnScrollIndex;
		}
		if (Vscroll.Value != FirstVisibleRowScrollIndex) {
			Vscroll.Value = FirstVisibleRowScrollIndex;
		}
	}

	private void AdjustScrollBarPositions() {
		Hscroll.Value = FirstVisibleColumnScrollIndex;
		Vscroll.Value = FirstVisibleRowScrollIndex;
	}

	private static int GetScrollMaximum(SeriesSizes sizes, int viewportSize) {
		int count = sizes.ScrollCount;
		if (count <= 1 || viewportSize <= 0) {
			return 0;
		}

		int used = 0;
		for (int index = count - 1; index >= 0; index--) {
			int size = sizes.GetSizeByScrollIndex(index);
			if (used > 0 && used + size > viewportSize) {
				return index + 1;
			}
			used += size;
			if (used >= viewportSize) {
				return index;
			}
		}
		return 0;
	}

	protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo) {
		base.OnRenderSizeChanged(sizeInfo);
		AdjustScrollbars();
	}

	private int ComputeDefaultRowHeaderLogicalWidth() {
		int widthLogical = _hostRowHeaderWidthLogical;
		if (_model != null && _modelRowCount > 0) {
			int content = Wider(0, _model.GetRowHeader(this, _modelRowCount - 1));
			int requiredLogical = ClampSize(
				LogicalPixels(content) + (RowHeaderAutoPadding * 2),
				OrDefault(RowHeaderAutoMinWidth, FastGridConfig.DefaultMinWidth),
				OrDefault(RowHeaderAutoMaxWidth, FastGridConfig.DefaultMaxWidth)
			);
			if (requiredLogical > widthLogical) {
				widthLogical = requiredLogical;
			}
		}
		return widthLogical;
	}

	private void EnsureRowHeaderFitsDigits() {
		if (_model == null || _modelRowCount <= 0 || _model.Layout?.RowHeaderWidth != null) {
			return;
		}

		int requiredLogical = ComputeDefaultRowHeaderLogicalWidth();
		int requiredDevice = DevicePixels(requiredLogical);
		if (requiredDevice > RowHeaderWidth) {
			_applyingLayout = true;
			try {
				RowHeaderWidth = requiredLogical;
			} finally {
				_applyingLayout = false;
			}
		}
	}

	private void GrowAutoColumnsForTailRow() {
		if (_drawBuffer == null || _model == null || _modelRowCount <= 0 || _modelColumnCount <= 0) {
			return;
		}

		int lastRow = _modelRowCount - 1;
		Dictionary<int, int>? manualWidths = _model.Layout?.ColumnWidths;
		bool grew = false;
		for (int col = 0; col < _modelColumnCount; col++) {
			if (manualWidths != null && manualWidths.ContainsKey(col)) {
				continue;
			}
			int prev = _columnSizes.GetSizeByModelIndex(col);
			int next = ColumnWidthFromContent(col, GetCellContentWidth(_model.GetCell(this, lastRow, col), _columnSizes.MaxSize));
			if (next > prev) {
				_columnSizes.PutSizeOverride(col, next);
				grew = true;
			}
		}
		if (grew) {
			_columnSizes.BuildIndex();
		}
	}

	public void NotifyRefresh(NotifyRefreshParameter? parameter = null) {
		if (hasDisposed) {
			return;
		}

		parameter ??= new NotifyRefreshParameter(recountColumnWidths: true);

		int prevRowCount = _modelRowCount;
		int prevColCount = _modelColumnCount;

		_modelRowCount = 0;
		_modelColumnCount = 0;
		if (_model != null) {
			_modelRowCount = _model.RowCount;
			_modelColumnCount = _model.ColumnCount;
		}

		UpdateSeriesCounts();

		// 若仅仅是后台增量追加行（行数变多、列数不变），保留用户当前的选区与滚动位置，避免阅读中被打断！
		bool isProgressiveRowAppend = !parameter.RecountColumnWidths
			&& _modelColumnCount == prevColCount
			&& _modelRowCount > prevRowCount
			&& prevRowCount > 0;

		if (!isProgressiveRowAppend) {
			FixCurrentCellAndSetSelectionToCurrentCell();
		}

		if (parameter.RecountColumnWidths) {
			RecountColumnWidths();
		} else if (isProgressiveRowAppend) {
			GrowAutoColumnsForTailRow();
		}
		RecountRowHeights();

		AdjustScrollbars();
		if (!isProgressiveRowAppend) {
			FixScrollPosition();
			ApplyLayout();
		} else {
			EnsureRowHeaderFitsDigits();
			AdjustScrollBarPositions();
		}
		InvalidateAll();
	}

	private void FixCurrentCellAndSetSelectionToCurrentCell() {
		int? col = CurrentCell.Column;
		int? row = CurrentCell.Row;

		if (col.HasValue) {
			if (col >= _realColumnCount) {
				col = _realColumnCount - 1;
			}
			if (col < 0) {
				col = null;
			}
		}

		if (row.HasValue) {
			if (row >= _realRowCount) {
				row = _realRowCount - 1;
			}
			if (row < 0) {
				row = null;
			}
		}

		ClearSelectedCells();
		_currentCell = new FastGridCellAddress(row, col);
		if (CurrentCell.IsCell) {
			Selection.SelectCell(new SimpleCellAddress(CurrentCell));
		}

		OnChangeSelectedCells(false);
	}

	private bool TryGetModelRowHeader(int row, out FastGridCell cell) {
		if (_model == null || row < 0 || row >= _modelRowCount) {
			cell = default;
			return false;
		}
		cell = _model.GetRowHeader(this, row);
		return true;
	}

	private bool TryGetModelColumnHeader(int col, out FastGridCell cell) {
		if (_model == null || col < 0 || col >= _modelColumnCount) {
			cell = default;
			return false;
		}
		cell = _model.GetColumnHeader(this, col);
		return true;
	}

	private bool TryGetModelCell(int row, int col, out FastGridCell cell) {
		if (_model == null || row < 0 || row >= _modelRowCount || col < 0 || col >= _modelColumnCount) {
			cell = default;
			return false;
		}
		cell = _model.GetCell(this, row, col);
		return true;
	}

	private bool TryGetColumnHeader(int col, out FastGridCell cell) => TryGetModelColumnHeader(_columnSizes.RealToModel(col), out cell);

	private bool TryGetRowHeader(int row, out FastGridCell cell) => TryGetModelRowHeader(_rowSizes.RealToModel(row), out cell);

	private bool TryGetCell(int row, int col, out FastGridCell cell) => TryGetModelCell(_rowSizes.RealToModel(row), _columnSizes.RealToModel(col), out cell);

	private bool TryGetCell(FastGridCellAddress address, out FastGridCell cell) {
		if (address.IsCell) {
			return TryGetCell(address.Row!.Value, address.Column!.Value, out cell);
		}
		if (address.IsRowHeader) {
			return TryGetRowHeader(address.Row!.Value, out cell);
		}
		if (address.IsColumnHeader) {
			return TryGetColumnHeader(address.Column!.Value, out cell);
		}
		if (address.IsGridHeader && _model != null) {
			cell = _model.GetGridHeader(this);
			return true;
		}
		cell = default;
		return false;
	}

	private void InvalidateCurrentCell() {
		if (CurrentCell.IsCell) {
			InvalidateCell(CurrentCell);
		}
		if (CurrentCell.Column.HasValue) {
			InvalidateColumnHeader(CurrentCell.Column.Value);
		}
		if (CurrentCell.Row.HasValue) {
			InvalidateRowHeader(CurrentCell.Row.Value);
		}
	}

	private void SetCurrentCell(FastGridCellAddress cell) {
		if (cell.IsRowHeader && CurrentCell.IsCell) {
			cell = new FastGridCellAddress(cell.Row, CurrentCell.Column);
		}
		if (cell.IsColumnHeader && CurrentCell.IsCell) {
			cell = new FastGridCellAddress(CurrentCell.Row, cell.Column);
		}

		using InvalidationContext ctx = CreateInvalidationContext();
		InvalidateCurrentCell();
		_currentCell = cell;
		InvalidateCurrentCell();
	}

	private SelectionRect? GetCellRectRows(FastGridCellAddress from, FastGridCellAddress to) {
		if (from.Row == null || to.Row == null) {
			return null;
		}
		bool isFromInFrozen = _rowSizes.IsIndexFrozen(from.Row.Value);
		bool isToInFrozen = _rowSizes.IsIndexFrozen(to.Row.Value);

		int minRow = Math.Min(from.Row.Value, to.Row.Value);
		int maxRow = Math.Max(from.Row.Value, to.Row.Value);

		if (maxRow >= _realRowCount) {
			maxRow = _realRowCount - 1;
		}

		if (isFromInFrozen && !isToInFrozen) {
			maxRow = _rowSizes.FrozenCount - 1;
		} else if (!isFromInFrozen && isToInFrozen) {
			minRow = FirstVisibleRowScrollIndex + _rowSizes.FrozenCount;
		}

		return new SelectionRect(
			new SimpleCellAddress(0, minRow),
			new SimpleCellAddress(_columnSizes.RealCount - 1, maxRow)
		);
	}

	private SelectionRect? GetCellRectColumns(FastGridCellAddress a, FastGridCellAddress b) {
		if (a.Column == null || b.Column == null) {
			return null;
		}

		int minCol = Math.Min(a.Column.Value, b.Column.Value);
		int maxCol = Math.Max(a.Column.Value, b.Column.Value);

		if (maxCol >= _realColumnCount) {
			maxCol = _realColumnCount - 1;
		}

		return new SelectionRect(
			new SimpleCellAddress(minCol, 0),
			new SimpleCellAddress(maxCol, _rowSizes.RealCount - 1)
		);
	}

	private SelectionRect? GetCellRect(FastGridCellAddress a, FastGridCellAddress b) {
		int minRow;
		int maxRow;
		int minCol;
		int maxCol;

		if (a.IsRowHeader) {
			minCol = 0;
			maxCol = _columnSizes.RealCount - 1;
		} else {
			if (a.Column == null || b.Column == null) {
				return null;
			}
			minCol = Math.Min(a.Column.Value, b.Column.Value);
			maxCol = Math.Max(a.Column.Value, b.Column.Value);
		}

		if (a.IsColumnHeader) {
			minRow = 0;
			maxRow = _rowSizes.RealCount - 1;
		} else {
			if (a.Row == null || b.Row == null) {
				return null;
			}
			minRow = Math.Min(a.Row.Value, b.Row.Value);
			maxRow = Math.Max(a.Row.Value, b.Row.Value);
		}

		if (maxRow >= _realRowCount) {
			maxRow = _realRowCount - 1;
		}
		if (maxCol >= _realColumnCount) {
			maxCol = _realColumnCount - 1;
		}

		return new SelectionRect(
			rectFrom: new SimpleCellAddress(minCol, minRow),
			rectTo: new SimpleCellAddress(maxCol, maxRow)
		);
	}

	private void SetHoverRow(int? row) {
		if (row == _mouseOverRow) {
			return;
		}
		using InvalidationContext ctx = CreateInvalidationContext();
		if (_mouseOverRow.HasValue) {
			InvalidateRow(_mouseOverRow.Value);
		}
		_mouseOverRow = row;
		if (_mouseOverRow.HasValue) {
			InvalidateRow(_mouseOverRow.Value);
		}
	}

	private void SetHoverColumn(int? col) {
		if (col == _mouseOverColumn) {
			return;
		}
		using InvalidationContext ctx = CreateInvalidationContext();
		if (_mouseOverColumn.HasValue) {
			InvalidateColumn(_mouseOverColumn.Value);
		}
		_mouseOverColumn = col;
		if (_mouseOverColumn.HasValue) {
			InvalidateColumn(_mouseOverColumn.Value);
		}
	}

	private void SetHoverRowHeader(int? row) {
		if (row == _mouseOverRowHeader) {
			return;
		}
		using InvalidationContext ctx = CreateInvalidationContext();
		if (_mouseOverRowHeader.HasValue) {
			InvalidateRowHeader(_mouseOverRowHeader.Value);
		}
		_mouseOverRowHeader = row;
		if (_mouseOverRowHeader.HasValue) {
			InvalidateRow(_mouseOverRowHeader.Value);
		}
	}

	private void SetHoverColumnHeader(int? column) {
		if (column == _mouseOverColumnHeader) {
			return;
		}
		using InvalidationContext ctx = CreateInvalidationContext();
		if (_mouseOverColumnHeader.HasValue) {
			InvalidateColumnHeader(_mouseOverColumnHeader.Value);
		}
		_mouseOverColumnHeader = column;
		if (_mouseOverColumnHeader.HasValue) {
			InvalidateColumn(_mouseOverColumnHeader.Value);
		}
	}

	private void SetHoverCell(FastGridCellAddress cell) {
		if (cell == _mouseOverCell) {
			return;
		}
		using InvalidationContext ctx = CreateInvalidationContext();
		if (!_mouseOverCell.IsEmpty) {
			InvalidateCell(_mouseOverCell);
		}
		_mouseOverCell = cell.IsEmpty ? FastGridCellAddress.Empty : cell;
		if (!_mouseOverCell.IsEmpty) {
			InvalidateCell(_mouseOverCell);
		}
	}

	private void ImageGridResized(object sender, SizeChangedEventArgs e) {
		if (hasDisposed) {
			return;
		}

		bool wasEmpty = _drawBuffer == null;
		double scaleX = DpiDetector.DpiXKoef;
		double scaleY = DpiDetector.DpiYKoef;
		int pixelWidth = WholeDevicePixels(ImageGrid.ActualWidth, scaleX);
		int pixelHeight = WholeDevicePixels(ImageGrid.ActualHeight, scaleY);
		if (pixelWidth > 0 && pixelHeight > 0) {
			if (_drawBuffer == null) {
				_drawBuffer = BitmapFactory.New(pixelWidth, pixelHeight);
				_drawBuffer.Clear(BackgroundColor);
			} else if (_drawBuffer.PixelWidth != pixelWidth || _drawBuffer.PixelHeight != pixelHeight) {
				WriteableBitmap oldBuffer = _drawBuffer;
				_drawBuffer = BitmapFactory.New(pixelWidth, pixelHeight);
				_drawBuffer.Clear(BackgroundColor);
				FreezeBuffer(oldBuffer);
			}
		} else {
			WriteableBitmap? oldBuffer = _drawBuffer;
			_drawBuffer = null;
			FreezeBuffer(oldBuffer);
		}
		Image.Source = _drawBuffer;
		Image.Margin = new Thickness(0);
		Image.Width = scaleX > 0 ? pixelWidth / scaleX : 0;
		Image.Height = scaleY > 0 ? pixelHeight / scaleY : 0;

		if (wasEmpty && _drawBuffer != null) {
			RecountColumnWidths();
			RecountRowHeights();
			ApplyLayout();
		}
		AdjustScrollbars();
		_isInvalidatedAll = true;
		_isInvalidated = true;
		RenderGrid();

		static int WholeDevicePixels(double dips, double scale) {
			if (scale <= 0 || dips <= 0) {
				return 0;
			}
			return (int)Math.Floor(dips * scale);
		}
	}

	public bool MoveCurrentCell(int? row, int? col, KeyEventArgs? e = null) {
		if (e != null) {
			e.Handled = true;
		}

		if (_realRowCount <= 0 || _realColumnCount <= 0) {
			return false;
		}

		InvalidateAll();
		ClearSelectedCells();
		InvalidateCurrentCell();

		if (row < 0) {
			row = 0;
		}
		if (row >= _realRowCount) {
			row = _realRowCount - 1;
		}
		if (col < 0) {
			col = 0;
		}
		if (col >= _realColumnCount) {
			col = _realColumnCount - 1;
		}

		_currentCell = new FastGridCellAddress(row, col);
		if (CurrentCell.IsCell) {
			Selection.SelectCell(new SimpleCellAddress(CurrentCell));
		}

		InvalidateCurrentCell();
		ScrollCurrentCellIntoView();
		OnChangeSelectedCells(true);
		return true;
	}

	private void RenderChanged() => InvalidateAll();

	private void OnUseClearTypePropertyChanged() {
		ClearCaches();
		RecalculateDefaultCellSize();
		RenderChanged();
	}

	internal bool IsModelCellInValidRange(FastGridCellAddress cell) {
		if (cell.Row.HasValue && (cell.Row.Value < 0 || cell.Row.Value >= _modelRowCount)) {
			return false;
		}
		if (cell.Column.HasValue && (cell.Column.Value < 0 || cell.Column.Value >= _modelColumnCount)) {
			return false;
		}
		return true;
	}

	public SelectionRect? GetSelectionRect() {
		SelectionRect? rect = Selection.Rect?.Copy();
		if (rect == null) {
			return null;
		}
		if (rect.RectFrom.Column >= _realColumnCount || rect.RectTo.Column >= _realColumnCount) {
			return null;
		}
		if (rect.RectFrom.Row >= _realRowCount || rect.RectTo.Row >= _realRowCount) {
			return null;
		}
		return rect;
	}

	public FastGridCellAddress CurrentModelCell {
		get => RealToModel(CurrentCell);
		set => CurrentCell = ModelToReal(value);
	}

	public int PositionToColumnIndex(Point point) {
		point.X *= DpiDetector.DpiXKoef;
		point.Y *= DpiDetector.DpiYKoef;
		FastGridCellAddress cell = GetCellAddress(point);
		return cell.Column ?? -1;
	}

	private bool isCopyingString = false;

	public async void CopyCurrentCells(bool includeHeaders = false) {
		if (isCopyingString || _model == null) {
			return;
		}
		isCopyingString = true;
		try {
			SelectionRect? selection = GetSelectionRect();
			if (selection == null) {
				return;
			}

			IFastGridModel model = _model;
			if (selection.GetCellsCount() == 1 && !includeHeaders) {
				SimpleCellAddress first = selection.GetFirstCell();
				int modelRow = _rowSizes.RealToModel(first.Row);
				int modelCol = _columnSizes.RealToModel(first.Column);
				if (modelRow >= 0 && modelRow < _modelRowCount && modelCol >= 0 && modelCol < _modelColumnCount) {
					string text = model.GetCell(this, modelRow, modelCol).Text ?? string.Empty;
					Clipboard.SetDataObject(text, true);
				}
				return;
			}

			int minRow = selection.RectFrom.Row;
			int maxRow = selection.RectTo.Row;
			int minCol = selection.RectFrom.Column;
			int maxCol = selection.RectTo.Column;

			int colSpan = maxCol - minCol + 1;
			int rowSpan = maxRow - minRow + 1;

			int[] modelCols = new int[colSpan];
			for (int c = 0; c < colSpan; c++) {
				modelCols[c] = _columnSizes.RealToModel(minCol + c);
			}

			int[] modelRows = new int[rowSpan];
			for (int r = 0; r < rowSpan; r++) {
				modelRows[r] = _rowSizes.RealToModel(minRow + r);
			}

			string? headerLine = null;
			if (includeHeaders) {
				StringBuilder hsb = new(colSpan * 16);
				for (int c = 0; c < colSpan; c++) {
					if (c > 0) {
						hsb.Append('\t');
					}
					int mc = modelCols[c];
					if (mc >= 0 && mc < _modelColumnCount) {
						AppendSanitizedTsvCell(hsb, model.GetColumnHeader(this, mc).Text);
					}
				}
				headerLine = hsb.ToString();
			}

			int maxRowSnapshot = _modelRowCount;
			int maxColSnapshot = _modelColumnCount;

			string tsv = await Task.Run(() => {
				int estimatedCap = Math.Min(64 * 1024 * 1024, (rowSpan + 1) * colSpan * 12);
				StringBuilder sb = new(Math.Max(256, estimatedCap));
				if (headerLine != null) {
					sb.AppendLine(headerLine);
				}

				for (int r = 0; r < rowSpan; r++) {
					int mr = modelRows[r];
					for (int c = 0; c < colSpan; c++) {
						if (c > 0) {
							sb.Append('\t');
						}
						int mc = modelCols[c];
						if (mr >= 0 && mr < maxRowSnapshot && mc >= 0 && mc < maxColSnapshot) {
							AppendSanitizedTsvCell(sb, model.GetCell(this, mr, mc).Text);
						}
					}
					if (r < rowSpan - 1) {
						sb.AppendLine();
					}
				}
				return sb.ToString();
			});

			Clipboard.SetDataObject(tsv, true);
		} catch (Exception ex) {
			ExceptionHandling?.Invoke(this, FastWpfGridExceptionType.CopyToClipboard, ex);
		} finally {
			isCopyingString = false;
		}
	}

	private static void AppendSanitizedTsvCell(StringBuilder sb, string? value) {
		if (string.IsNullOrEmpty(value)) {
			return;
		}
		if (value.AsSpan().IndexOfAny('\t', '\r', '\n') >= 0) {
			sb.Append('"');
			foreach (char ch in value) {
				if (ch == '"') {
					sb.Append("\"\"");
				} else {
					sb.Append(ch);
				}
			}
			sb.Append('"');
		} else {
			sb.Append(value);
		}
	}

	public void AutoColumnWidth() {
		UpdateSeriesCounts();
		EnsureRowHeaderFitsDigits();
		RecountColumnWidths();
		RememberAllColumnWidths();
		RecountRowHeights();
		AdjustScrollbars();
		AdjustScrollBarPositions();
		InvalidateAll();
	}

	public static int CalculateActualWidth(int width, Visual visual) => ScaleLogicalToDevice(width, DpiDetector.DpiXKoef);

	public static int CalculateActualHeight(int height, Visual visual) => ScaleLogicalToDevice(height, DpiDetector.DpiYKoef);

	private static int ScaleLogicalToDevice(int logical, double scale) {
		if (scale <= 0) {
			scale = 1;
		}
		if (logical >= int.MaxValue / 4) {
			return int.MaxValue;
		}
		return (int)Math.Round(logical * scale);
	}

	private static int LogicalSize(int device, double scale) {
		int guess = (int)Math.Round(device / scale);
		if (guess < 1) {
			guess = 1;
		}

		int best = guess;
		int bestError = int.MaxValue;
		bool bestFits = false;
		for (int candidate = Math.Max(1, guess - 2); candidate <= guess + 2; candidate++) {
			int actual = ScaleLogicalToDevice(candidate, scale);
			int error = Math.Abs(actual - device);
			bool fits = actual >= device;
			if (error < bestError || (error == bestError && fits && !bestFits)) {
				best = candidate;
				bestError = error;
				bestFits = fits;
			}
		}
		return best;
	}

	public void ApplyLayout() {
		if (_applyingLayout || _model?.Layout == null) {
			return;
		}

		_applyingLayout = true;
		try {
			FastGridLayout layout = _model.Layout;
			RowHeaderWidth = layout.RowHeaderWidth ?? ComputeDefaultRowHeaderLogicalWidth();

			Dictionary<int, int>? widths = layout.ColumnWidths;
			if (widths != null) {
				foreach (KeyValuePair<int, int> pair in widths) {
					if (pair.Key < 0 || pair.Key >= _modelColumnCount) {
						continue;
					}
					int real = _columnSizes.ModelToReal(pair.Key);
					if (real < 0) {
						continue;
					}
					_columnSizes.ResizeNoBuild(real, DevicePixels(pair.Value));
				}
				if (widths.Count > 0) {
					_columnSizes.BuildIndex();
				}
			}

			AdjustScrollbars();
			int rowMaximum = (int)Math.Round(Vscroll.Maximum);
			int columnMaximum = (int)Math.Round(Hscroll.Maximum);
			int row = Math.Clamp(layout.FirstVisibleRowScrollIndex, 0, Math.Max(0, rowMaximum));
			int column = Math.Clamp(layout.FirstVisibleColumnScrollIndex, 0, Math.Max(0, columnMaximum));

			ScrollContent(row, column);
			AdjustScrollBarPositions();
			InvalidateAll();
		} finally {
			_applyingLayout = false;
		}
	}

	private void RememberRowHeaderWidth() {
		if (_applyingLayout) {
			return;
		}
		if (ReadLocalValue(RowHeaderWidthProperty) is not int logical) {
			return;
		}
		if (_model?.Layout == null) {
			_hostRowHeaderWidthLogical = logical;
			return;
		}
		_model.Layout.RowHeaderWidth = logical;
	}

	private void RememberColumnWidth(int modelColumn, int logicalWidth) {
		if (_applyingLayout || _model?.Layout == null || modelColumn < 0) {
			return;
		}
		_model.Layout.ColumnWidths ??= [];
		_model.Layout.ColumnWidths[modelColumn] = logicalWidth;
	}

	private void RememberAllColumnWidths() {
		if (_applyingLayout || _model?.Layout == null) {
			return;
		}
		for (int column = 0; column < _modelColumnCount; column++) {
			RememberColumnWidth(column, LogicalPixels(_columnSizes.GetSizeByModelIndex(column)));
		}
	}

	private void RememberScroll() {
		if (_model?.Layout == null) {
			return;
		}
		_model.Layout.FirstVisibleRowScrollIndex = FirstVisibleRowScrollIndex;
		_model.Layout.FirstVisibleColumnScrollIndex = FirstVisibleColumnScrollIndex;
	}

	public void SetColumnWidth(int width, params int[] columnIndexes) {
		int logical = width;
		width = CalculateActualWidth(width, this);
		if (columnIndexes == null || columnIndexes.Length == 0) {
			_columnSizes.ResizeNoBuild(width);
			if (!_applyingLayout) {
				for (int column = 0; column < _modelColumnCount; column++) {
					if (_columnSizes.HasSizeOverride(column)) {
						RememberColumnWidth(column, logical);
					}
				}
			}
		} else {
			foreach (int index in columnIndexes) {
				_columnSizes.ResizeNoBuild(index, width);
				if (!_applyingLayout) {
					RememberColumnWidth(_columnSizes.RealToModel(index), logical);
				}
			}
		}
		_columnSizes.BuildIndex();
		AdjustScrollbars();
		AdjustScrollBarPositions();
		InvalidateAll();
	}

	public int GetColumnWidth(int columnIndex) => _columnSizes.GetSizeByModelIndex(columnIndex);

	public void SetColumnHeaderHeight(int height) => ColumnHeaderHeight = height;

	public void SetRowHeaderWidth(int width) => RowHeaderWidth = width;

	private void ReleaseDrawBuffer() {
		WriteableBitmap? buffer = _drawBuffer;
		_drawBuffer = null;
		Image?.Source = null;
		FreezeBuffer(buffer);
	}

	private static void FreezeBuffer(WriteableBitmap? buffer) {
		if (buffer is not null && buffer.CanFreeze) {
			buffer.Freeze();
		}
	}

	protected virtual void Dispose(bool disposing) {
		if (hasDisposed) {
			return;
		}

		hasDisposed = true;

		if (disposing) {
			_model?.DetachView(this);
			Unloaded -= OnControlUnloaded;

			void ReleaseUi() {
				ReleaseInteractionState();
				ReleaseDrawBuffer();
				_dragTimer.Tick -= DragTimer_Tick;
				if (_tooltipTimer != null) {
					_tooltipTimer.Tick -= TooltipTimer_Tick;
					_tooltipTimer.IsEnabled = false;
				}
			}

			if (!CheckAccess()) {
				if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished) {
					_ = Dispatcher.BeginInvoke(ReleaseUi);
				}
			} else {
				ReleaseUi();
			}
		}

		_glyphFonts.Clear();
		_rowSizes.Dispose();
		_columnSizes.Dispose();

		_invalidatedRows.Clear();
		_invalidatedColumns.Clear();
		_invalidatedCells.Clear();
		_invalidatedRowHeaders.Clear();
		_invalidatedColumnHeaders.Clear();

		Selection.Clear();
	}

	public void Dispose() => Dispose(disposing: true);
}

public class NotifyRefreshParameter {
	public bool RecountColumnWidths { get; } = false;

	public NotifyRefreshParameter() {
	}

	public NotifyRefreshParameter(bool recountColumnWidths) {
		RecountColumnWidths = recountColumnWidths;
	}
}