using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace RW.Icons;

/// <summary>
/// 轻量级矢量图标控件：零 Viewbox、零 ControlTemplate、单 Visual 节点直接 OnRender 绘制。
/// 默认 24px 居中并按 SVG ViewBox 等比居中绘制以完整保留光学留白（Optical Padding），
/// 支持通过 IconSize=Auto 按当前渲染尺寸自动命中像素级网格，并通过 ColorMode=Auto 统一支持单色与渐变/彩色图标。
/// </summary>
public class IconView : FrameworkElement {
	public const double DefaultFontSize = 24.0;

	static IconView() {
		DefaultStyleKeyProperty.OverrideMetadata(typeof(IconView), new FrameworkPropertyMetadata(typeof(IconView)));
	}

	public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
		nameof(Icon),
		typeof(IconNameEnum),
		typeof(IconView),
		new FrameworkPropertyMetadata(IconNameEnum.Empty, FrameworkPropertyMetadataOptions.AffectsRender)
	);

	public static readonly DependencyProperty IconSizeProperty = DependencyProperty.Register(
		nameof(IconSize),
		typeof(IconSizeEnum),
		typeof(IconView),
		new FrameworkPropertyMetadata(IconSizeEnum.Auto, FrameworkPropertyMetadataOptions.AffectsRender)
	);

	public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
		typeof(IconView),
		new FrameworkPropertyMetadata(
			Brushes.Black,
			FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender
		)
	);

	public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(
		typeof(IconView),
		new FrameworkPropertyMetadata(
			DefaultFontSize,
			FrameworkPropertyMetadataOptions.Inherits
				| FrameworkPropertyMetadataOptions.AffectsMeasure
				| FrameworkPropertyMetadataOptions.AffectsRender
		)
	);

	public static readonly DependencyProperty ColorModeProperty = DependencyProperty.Register(
		nameof(ColorMode),
		typeof(IconColorMode),
		typeof(IconView),
		new FrameworkPropertyMetadata(IconColorMode.Auto, FrameworkPropertyMetadataOptions.AffectsRender)
	);

	public static readonly DependencyProperty PreserveViewBoxProperty = DependencyProperty.Register(
		nameof(PreserveViewBox),
		typeof(bool),
		typeof(IconView),
		new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender)
	);

	public IconNameEnum Icon {
		get => (IconNameEnum)GetValue(IconProperty);
		set => SetValue(IconProperty, value);
	}

	public IconSizeEnum IconSize {
		get => (IconSizeEnum)GetValue(IconSizeProperty);
		set => SetValue(IconSizeProperty, value);
	}

	public Brush Foreground {
		get => (Brush)GetValue(ForegroundProperty);
		set => SetValue(ForegroundProperty, value);
	}

	public double FontSize {
		get => (double)GetValue(FontSizeProperty);
		set => SetValue(FontSizeProperty, value);
	}

	public IconColorMode ColorMode {
		get => (IconColorMode)GetValue(ColorModeProperty);
		set => SetValue(ColorModeProperty, value);
	}

	public bool PreserveViewBox {
		get => (bool)GetValue(PreserveViewBoxProperty);
		set => SetValue(PreserveViewBoxProperty, value);
	}

	public Geometry Geometry => IconSize == IconSizeEnum.Auto
		? IconLibrary.GetGeometryForPixels(Icon, FontSize)
		: IconLibrary.GetGeometry(Icon, IconSize);

	public Rect ViewBox => IconSize == IconSizeEnum.Auto
		? IconLibrary.GetViewBoxInternal(Icon, FontSize)
		: IconLibrary.GetViewBox(Icon, IconSize);

	protected override Size MeasureOverride(Size availableSize) {
		double size = FontSize;
		if (double.IsNaN(size) || double.IsInfinity(size) || size < 0) {
			size = DefaultFontSize;
		}

		double desiredWidth = !double.IsNaN(Width) ? Width : (!double.IsNaN(Height) ? Height : size);
		double desiredHeight = !double.IsNaN(Height) ? Height : (!double.IsNaN(Width) ? Width : size);

		return new Size(
			Math.Min(desiredWidth, availableSize.Width),
			Math.Min(desiredHeight, availableSize.Height)
		);
	}

	protected override void OnRender(DrawingContext drawingContext) {
		if (RenderSize.Width <= 0 || RenderSize.Height <= 0) {
			return;
		}

		Rect bounds = new(RenderSize);
		drawingContext.DrawRectangle(Brushes.Transparent, null, bounds);
		IconLibrary.Draw(drawingContext, Icon, Foreground, bounds, ColorMode, PreserveViewBox, IconSize);
	}
}
