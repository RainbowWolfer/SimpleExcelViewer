using System;
using System.Windows;
using System.Windows.Media;

namespace FastWpfGrid;

public partial class FastGridControl
{
	private Color _cellFontColor = Color.FromRgb(17, 24, 39);
	private Color _headerBackground = Color.FromRgb(243, 244, 246);
	private Color _headerCurrentBackground = Color.FromRgb(219, 234, 254);
	private Color _selectedColor = Color.FromRgb(37, 99, 235);
	private Color _selectedTextColor = Colors.White;
	private Color _mouseOverRowColor = Color.FromRgb(241, 245, 249);
	private string _cellFontName = "Segoe UI";
	private Color _gridLineColor = Color.FromRgb(229, 231, 235);
	private int _cellPaddingHorizontal = 4;
	private int _cellPaddingVertical = 3;
	private int _blockPadding = 2;
	private int _columnResizeThreshold = 6;
	private int? _minColumnWidthOverride = 48;

	private Color[] _alternatingColors =
	[
		Colors.White,
		Color.FromRgb(249, 250, 251),
	];

	private Color _activeRegionFrameColor = Color.FromRgb(0xAA, 0xAA, 0xFF);
	private Color _activeRegionHoverFillColor = Color.FromRgb(0xAA, 0xFF, 0xFF);

	public int ColumnResizeThreshold
	{
		get => _columnResizeThreshold;
		set => _columnResizeThreshold = value;
	}

	public string CellFontName
	{
		get => _cellFontName;
		set
		{
			_cellFontName = value;
			RecalculateDefaultCellSize();
			RenderChanged();
		}
	}

	public int? MinColumnWidthOverride
	{
		get => _minColumnWidthOverride;
		set
		{
			_minColumnWidthOverride = value;
			RecalculateDefaultCellSize();
			InvalidateAll();
		}
	}

	public int MinColumnWidth
	{
		get
		{
			if (_minColumnWidthOverride.HasValue)
			{
				return Math.Max(_minColumnWidthOverride.Value, 1);
			}
			else
			{
				return _columnSizes.DefaultSize;
			}
		}
	}

	public int CellFontSize
	{
		get => (int)GetValue(CellFontSizeProperty);
		set => SetValue(CellFontSizeProperty, value);
	}

	public static readonly DependencyProperty CellFontSizeProperty = DependencyProperty.Register(
		nameof(CellFontSize),
		typeof(int),
		typeof(FastGridControl),
		new PropertyMetadata(12, OnCellFontSizeChanged)
	);

	private static void OnCellFontSizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		FastGridControl view = (FastGridControl)d;

		view.RecountRowHeights();
		view.AdjustScrollbars();
		view.FixScrollPosition();
		view.RecalculateDefaultCellSize();
		view.InvalidateAll();
	}

	public int RowHeightReserve
	{
		get => _rowHeightReserve;
		set
		{
			_rowHeightReserve = value;
			RecalculateDefaultCellSize();
			RenderGrid();
		}
	}

	public Color CellFontColor
	{
		get => _cellFontColor;
		set
		{
			_cellFontColor = value;
			RenderGrid();
		}
	}

	public Color SelectedColor
	{
		get => _selectedColor;
		set
		{
			_selectedColor = value;
			RenderGrid();
		}
	}

	public Color SelectedTextColor
	{
		get => _selectedTextColor;
		set
		{
			_selectedTextColor = value;
			RenderGrid();
		}
	}

	public Color MouseOverRowColor
	{
		get => _mouseOverRowColor;
		set => _mouseOverRowColor = value;
	}

	public Color GridLineColor
	{
		get => _gridLineColor;
		set
		{
			_gridLineColor = value;
			RenderChanged();
		}
	}

	public Color[] AlternatingColors
	{
		get => _alternatingColors;
		set
		{
			if (value.Length < 1)
			{
				throw new Exception("Invalid value");
			}

			_alternatingColors = value;
			RenderChanged();
		}
	}

	public int CellPaddingHorizontal
	{
		get => _cellPaddingHorizontal;
		set
		{
			_cellPaddingHorizontal = value;
			RenderChanged();
		}
	}

	public int CellPaddingVertical
	{
		get => _cellPaddingVertical;
		set
		{
			_cellPaddingVertical = value;
			RenderChanged();
		}
	}

	public int BlockPadding
	{
		get => _blockPadding;
		set
		{
			_blockPadding = value;
			RenderChanged();
		}
	}

	public Color HeaderBackground
	{
		get => _headerBackground;
		set
		{
			_headerBackground = value;
			RenderChanged();
		}
	}

	public Color HeaderCurrentBackground
	{
		get => _headerCurrentBackground;
		set
		{
			_headerCurrentBackground = value;
			RenderChanged();
		}
	}

	public Color ActiveRegionFrameColor
	{
		get => _activeRegionFrameColor;
		set
		{
			_activeRegionFrameColor = value;
			RenderChanged();
		}
	}

	public Color ActiveRegionHoverFillColor
	{
		get => _activeRegionHoverFillColor;
		set => _activeRegionHoverFillColor = value;
	}

	public Color BackgroundColor
	{
		get => (Color)GetValue(BackgroundColorProperty);
		set => SetValue(BackgroundColorProperty, value);
	}

	public static readonly DependencyProperty BackgroundColorProperty = DependencyProperty.Register(
		nameof(BackgroundColor),
		typeof(Color),
		typeof(FastGridControl),
		new PropertyMetadata(Colors.White, OnBackgroundColorChanged)
	);

	private static void OnBackgroundColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		if (d is FastGridControl view)
		{
			view.SyncImageGridBackground();
			view.InvalidateAll();
		}
	}

	private void SyncImageGridBackground()
	{
		SolidColorBrush brush = new(BackgroundColor);
		brush.Freeze();
		Background = brush;
		if (ImageGrid != null)
		{
			ImageGrid.Background = brush;
		}
	}
}
