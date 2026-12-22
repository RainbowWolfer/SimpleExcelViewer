using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace FastWpfGrid;

public delegate void CellDoubleClick(FastGridControl sender, FastGridCellAddress address);

public partial class FastGridControl {
	public event CellDoubleClick? CellDoubleClick;

	public bool EnableVerticalScroll {
		get => (bool)GetValue(EnableVerticalScrollProperty);
		set => SetValue(EnableVerticalScrollProperty, value);
	}

	public static readonly DependencyProperty EnableVerticalScrollProperty = DependencyProperty.Register(
		nameof(EnableVerticalScroll),
		typeof(bool),
		typeof(FastGridControl),
		new PropertyMetadata(true)
	);

	public bool EnableHorizontalScroll {
		get => (bool)GetValue(EnableHorizontalScrollProperty);
		set => SetValue(EnableHorizontalScrollProperty, value);
	}

	public static readonly DependencyProperty EnableHorizontalScrollProperty = DependencyProperty.Register(
		nameof(EnableHorizontalScroll),
		typeof(bool),
		typeof(FastGridControl),
		new PropertyMetadata(true)
	);

	public bool AllowSelectAll {
		get => (bool)GetValue(AllowSelectAllProperty);
		set => SetValue(AllowSelectAllProperty, value);
	}

	public static readonly DependencyProperty AllowSelectAllProperty = DependencyProperty.Register(
		nameof(AllowSelectAll),
		typeof(bool),
		typeof(FastGridControl),
		new PropertyMetadata(true)
	);

	public bool UseSystemFont {
		get => (bool)GetValue(UseSystemFontProperty);
		set => SetValue(UseSystemFontProperty, value);
	}

	public static readonly DependencyProperty UseSystemFontProperty = DependencyProperty.Register(
		nameof(UseSystemFont),
		typeof(bool),
		typeof(FastGridControl),
		new PropertyMetadata(true, OnUseSystemFontChanged)
	);

	private static void OnUseSystemFontChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
		FastGridControl view = (FastGridControl)d;
		view.ApplySystemFont();
	}

	private void ApplySystemFont() {
		if (UseSystemFont) {
			FontFamily messageFont = SystemFonts.MessageFontFamily;
			FontFamily = messageFont;
			CellFontName = messageFont.Source;
			return;
		}

		ClearValue(FontFamilyProperty);
		CellFontName = "Arial";
	}

	public Thickness InnerPadding {
		get => (Thickness)GetValue(InnerPaddingProperty);
		set => SetValue(InnerPaddingProperty, value);
	}

	public static readonly DependencyProperty InnerPaddingProperty = DependencyProperty.Register(
		nameof(InnerPadding),
		typeof(Thickness),
		typeof(FastGridControl),
		new PropertyMetadata(new Thickness(0))
	);

	public Cursor ColumnReorderDragCursor {
		get => (Cursor)GetValue(ColumnReorderDragCursorProperty);
		set => SetValue(ColumnReorderDragCursorProperty, value);
	}

	public static readonly DependencyProperty ColumnReorderDragCursorProperty = DependencyProperty.Register(
		nameof(ColumnReorderDragCursor),
		typeof(Cursor),
		typeof(FastGridControl),
		new PropertyMetadata(Cursors.UpArrow)
	);

	public object? CornerContent {
		get => GetValue(CornerContentProperty);
		set => SetValue(CornerContentProperty, value);
	}

	public static readonly DependencyProperty CornerContentProperty = DependencyProperty.Register(
		nameof(CornerContent),
		typeof(object),
		typeof(FastGridControl),
		new PropertyMetadata(null)
	);

	public int ColumnHeaderHeight {
		get => (int)GetValue(ColumnHeaderHeightProperty);
		set => SetValue(ColumnHeaderHeightProperty, value);
	}

	public static readonly DependencyProperty ColumnHeaderHeightProperty = DependencyProperty.Register(
		nameof(ColumnHeaderHeight),
		typeof(int),
		typeof(FastGridControl),
		new FrameworkPropertyMetadata(18, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnColumnHeaderHeightChanged, CoerceColumnHeaderHeight)
	);

	private static object CoerceColumnHeaderHeight(DependencyObject d, object baseValue) {
		if (baseValue is int height) {
			return CalculateActualHeight(height, (Visual)d);
		}
		return baseValue;
	}

	private static void OnColumnHeaderHeightChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
		if (d is FastGridControl view) {
			view.InvalidateAll();
		}
	}

	public int RowHeaderWidth {
		get => (int)GetValue(RowHeaderWidthProperty);
		set => SetValue(RowHeaderWidthProperty, value);
	}

	public static readonly DependencyProperty RowHeaderWidthProperty = DependencyProperty.Register(
		nameof(RowHeaderWidth),
		typeof(int),
		typeof(FastGridControl),
		new FrameworkPropertyMetadata(60, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnRowHeaderWidthChanged, CoerceRowHeaderWidth)
	);

	private static object CoerceRowHeaderWidth(DependencyObject d, object baseValue) {
		if (baseValue is int width) {
			return CalculateActualWidth(width, (Visual)d);
		}
		return baseValue;
	}

	private static void OnRowHeaderWidthChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
		if (d is FastGridControl view) {
			view.RememberRowHeaderWidth();
			view.InvalidateAll();
		}
	}

	public int RowHeaderAutoPadding {
		get => (int)GetValue(RowHeaderAutoPaddingProperty);
		set => SetValue(RowHeaderAutoPaddingProperty, value);
	}

	public static readonly DependencyProperty RowHeaderAutoPaddingProperty = DependencyProperty.Register(
		nameof(RowHeaderAutoPadding),
		typeof(int),
		typeof(FastGridControl),
		new PropertyMetadata(10)
	);

	public int? RowHeaderAutoMinWidth {
		get => (int?)GetValue(RowHeaderAutoMinWidthProperty);
		set => SetValue(RowHeaderAutoMinWidthProperty, value);
	}

	public static readonly DependencyProperty RowHeaderAutoMinWidthProperty = DependencyProperty.Register(
		nameof(RowHeaderAutoMinWidth),
		typeof(int?),
		typeof(FastGridControl),
		new PropertyMetadata(null)
	);

	public int? RowHeaderAutoMaxWidth {
		get => (int?)GetValue(RowHeaderAutoMaxWidthProperty);
		set => SetValue(RowHeaderAutoMaxWidthProperty, value);
	}

	public static readonly DependencyProperty RowHeaderAutoMaxWidthProperty = DependencyProperty.Register(
		nameof(RowHeaderAutoMaxWidth),
		typeof(int?),
		typeof(FastGridControl),
		new PropertyMetadata(null)
	);

	public int? RowHeaderDragMinWidth {
		get => (int?)GetValue(RowHeaderDragMinWidthProperty);
		set => SetValue(RowHeaderDragMinWidthProperty, value);
	}

	public static readonly DependencyProperty RowHeaderDragMinWidthProperty = DependencyProperty.Register(
		nameof(RowHeaderDragMinWidth),
		typeof(int?),
		typeof(FastGridControl),
		new PropertyMetadata(null)
	);

	public int? RowHeaderDragMaxWidth {
		get => (int?)GetValue(RowHeaderDragMaxWidthProperty);
		set => SetValue(RowHeaderDragMaxWidthProperty, value);
	}

	public static readonly DependencyProperty RowHeaderDragMaxWidthProperty = DependencyProperty.Register(
		nameof(RowHeaderDragMaxWidth),
		typeof(int?),
		typeof(FastGridControl),
		new PropertyMetadata(null)
	);

	public ICommand? CellDoubleClickCommand {
		get => (ICommand?)GetValue(CellDoubleClickCommandProperty);
		set => SetValue(CellDoubleClickCommandProperty, value);
	}

	public static readonly DependencyProperty CellDoubleClickCommandProperty = DependencyProperty.Register(
		nameof(CellDoubleClickCommand),
		typeof(ICommand),
		typeof(FastGridControl),
		new PropertyMetadata(null)
	);

	public IFastGridModel? Model {
		get => (IFastGridModel?)GetValue(ModelProperty);
		set => SetValue(ModelProperty, value);
	}

	public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(
		nameof(Model),
		typeof(IFastGridModel),
		typeof(FastGridControl),
		new PropertyMetadata(null, OnModelPropertyChanged)
	);

	private static void OnModelPropertyChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e) => ((FastGridControl)dependencyObject).OnModelPropertyChanged();

	public bool UseClearType {
		get => (bool)GetValue(UseClearTypeProperty);
		set => SetValue(UseClearTypeProperty, value);
	}

	public static readonly DependencyProperty UseClearTypeProperty = DependencyProperty.Register(
		nameof(UseClearType),
		typeof(bool),
		typeof(FastGridControl),
		new PropertyMetadata(true, OnUseClearTypePropertyChanged)
	);

	private static void OnUseClearTypePropertyChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e) => ((FastGridControl)dependencyObject).OnUseClearTypePropertyChanged();

	public bool AllowFlexibleRows {
		get => (bool)GetValue(AllowFlexibleRowsProperty);
		set => SetValue(AllowFlexibleRowsProperty, value);
	}

	public static readonly DependencyProperty AllowFlexibleRowsProperty = DependencyProperty.Register(
		nameof(AllowFlexibleRows),
		typeof(bool),
		typeof(FastGridControl),
		new PropertyMetadata(false, OnAllowFlexibleRowsPropertyChanged)
	);

	private static void OnAllowFlexibleRowsPropertyChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e) => ((FastGridControl)dependencyObject).OnAllowFlexibleRowsPropertyChanged();

	public bool EnableMouseHoverCellBackground {
		get => (bool)GetValue(EnableMouseHoverCellBackgroundProperty);
		set => SetValue(EnableMouseHoverCellBackgroundProperty, value);
	}

	public static readonly DependencyProperty EnableMouseHoverCellBackgroundProperty = DependencyProperty.Register(
		nameof(EnableMouseHoverCellBackground),
		typeof(bool),
		typeof(FastGridControl),
		new PropertyMetadata(false)
	);
}