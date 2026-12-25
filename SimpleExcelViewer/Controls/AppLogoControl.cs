using System.Windows;
using System.Windows.Media;

namespace SimpleExcelViewer.Controls;

/// <summary>
/// 与软件多帧 Icon.ico / Icon.png 同源几何的纯矢量软件标志控件：
/// 在启动页、关于弹窗等任意 DPI 缩放与尺寸下均保持 100% 锐利边缘，杜绝位图拉伸模糊。
/// </summary>
public sealed class AppLogoControl : FrameworkElement {
	private static readonly Brush BaseGradient;
	private static readonly Brush HeaderBrush;
	private static readonly Brush WhiteCellBrush;
	private static readonly Brush MintCellBrush;
	private static readonly Brush FocusRowBrush;
	private static readonly Brush HeaderPillBrush;
	private static readonly Pen RimPen;
	private static readonly Geometry BaseClipGeometry;
	private static readonly Geometry RimGeometry;

	static AppLogoControl() {
		LinearGradientBrush bg = new(
			Color.FromRgb(22, 131, 83),
			Color.FromRgb(14, 91, 58),
			new Point(0.2, 0.0),
			new Point(0.8, 1.0)
		);
		bg.Freeze();
		BaseGradient = bg;

		HeaderBrush = FrozenSolid(11, 74, 47);
		WhiteCellBrush = FrozenSolid(245, 251, 248);
		MintCellBrush = FrozenSolid(166, 227, 197);
		FocusRowBrush = FrozenSolid(110, 231, 183);
		HeaderPillBrush = FrozenSolid(134, 219, 179);

		LinearGradientBrush rim = new(
			Color.FromArgb(70, 255, 255, 255),
			Color.FromArgb(20, 255, 255, 255),
			new Point(0, 0),
			new Point(0, 1)
		);
		rim.Freeze();
		Pen pen = new(rim, 2.0);
		pen.Freeze();
		RimPen = pen;

		RectangleGeometry clip = new(new Rect(16, 16, 224, 224), 48, 48);
		clip.Freeze();
		BaseClipGeometry = clip;

		RectangleGeometry rimGeo = new(new Rect(17, 17, 222, 222), 47, 47);
		rimGeo.Freeze();
		RimGeometry = rimGeo;
	}

	private static SolidColorBrush FrozenSolid(byte r, byte g, byte b) {
		SolidColorBrush brush = new(Color.FromRgb(r, g, b));
		brush.Freeze();
		return brush;
	}

	public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
		nameof(Size),
		typeof(double),
		typeof(AppLogoControl),
		new FrameworkPropertyMetadata(48.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender)
	);

	public double Size {
		get => (double)GetValue(SizeProperty);
		set => SetValue(SizeProperty, value);
	}

	protected override Size MeasureOverride(Size availableSize) {
		double s = Math.Max(0, Size);
		return new Size(s, s);
	}

	protected override void OnRender(DrawingContext dc) {
		double target = Math.Min(ActualWidth, ActualHeight);
		if (target <= 0) {
			return;
		}

		double scale = target / 256.0;
		dc.PushTransform(new ScaleTransform(scale, scale));

		dc.DrawGeometry(BaseGradient, null, BaseClipGeometry);
		dc.PushClip(BaseClipGeometry);

		dc.DrawRectangle(HeaderBrush, null, new Rect(16, 16, 224, 64));
		dc.DrawRoundedRectangle(HeaderPillBrush, null, new Rect(48, 40, 48, 16), 6, 6);
		dc.DrawRoundedRectangle(WhiteCellBrush, null, new Rect(112, 40, 96, 16), 6, 6);

		dc.DrawRoundedRectangle(MintCellBrush, null, new Rect(48, 96, 48, 28), 8, 8);
		dc.DrawRoundedRectangle(WhiteCellBrush, null, new Rect(112, 96, 96, 28), 8, 8);

		dc.DrawRoundedRectangle(FocusRowBrush, null, new Rect(48, 136, 48, 28), 8, 8);
		dc.DrawRoundedRectangle(FocusRowBrush, null, new Rect(112, 136, 96, 28), 8, 8);

		dc.DrawRoundedRectangle(MintCellBrush, null, new Rect(48, 176, 48, 28), 8, 8);
		dc.DrawRoundedRectangle(WhiteCellBrush, null, new Rect(112, 176, 96, 28), 8, 8);

		dc.Pop();
		dc.DrawGeometry(null, RimPen, RimGeometry);
		dc.Pop();
	}
}
