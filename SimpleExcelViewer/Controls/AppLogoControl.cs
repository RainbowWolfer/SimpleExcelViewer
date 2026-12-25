using System.Windows;
using System.Windows.Media;

namespace SimpleExcelViewer.Controls;

/// <summary>
/// 与多帧光学对齐 Icon.ico / Icon.png 同源几何的纯矢量软件标志控件：
/// 按当前显示器真实物理像素（Device Pixels）执行多档光学尺寸切换与整数像素网格对齐，
/// 在任意 DPI（100% / 125% / 150% / 200%）与任意尺寸下均保持边缘锐利、间距均衡。
/// </summary>
public sealed class AppLogoControl : FrameworkElement {
	private static readonly Brush BaseGradient;
	private static readonly Brush HeaderBrush;
	private static readonly Brush HeaderSepBrush;
	private static readonly Brush HeaderPillBrush;
	private static readonly Brush WhiteCellBrush;
	private static readonly Brush MintCellBrush;
	private static readonly Brush ActiveRowBrush;
	private static readonly Brush RimGradient;

	static AppLogoControl() {
		LinearGradientBrush bg = new(
			Color.FromRgb(34, 178, 112),
			Color.FromRgb(16, 124, 75),
			new Point(0.15, 0.0),
			new Point(0.85, 1.0)
		);
		bg.Freeze();
		BaseGradient = bg;

		HeaderBrush = FrozenSolid(11, 86, 52);
		HeaderSepBrush = FrozenArgb(92, 134, 239, 188);
		HeaderPillBrush = FrozenSolid(94, 234, 172);
		WhiteCellBrush = FrozenSolid(255, 255, 255);
		MintCellBrush = FrozenSolid(183, 244, 216);
		ActiveRowBrush = FrozenSolid(110, 242, 184);

		LinearGradientBrush rim = new(
			Color.FromArgb(135, 167, 243, 208),
			Color.FromArgb(65, 52, 211, 153),
			new Point(0.0, 0.0),
			new Point(0.0, 1.0)
		);
		rim.Freeze();
		RimGradient = rim;
	}

	public AppLogoControl() {
		SnapsToDevicePixels = true;
		UseLayoutRounding = true;
	}

	private static SolidColorBrush FrozenSolid(byte r, byte g, byte b) {
		SolidColorBrush brush = new(Color.FromRgb(r, g, b));
		brush.Freeze();
		return brush;
	}

	private static SolidColorBrush FrozenArgb(byte a, byte r, byte g, byte b) {
		SolidColorBrush brush = new(Color.FromArgb(a, r, g, b));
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

	protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) {
		base.OnDpiChanged(oldDpi, newDpi);
		InvalidateVisual();
	}

	protected override void OnRender(DrawingContext dc) {
		double targetDip = Math.Min(ActualWidth, ActualHeight);
		if (targetDip <= 0) {
			return;
		}

		DpiScale dpi = VisualTreeHelper.GetDpi(this);
		int px = Math.Max(12, (int)Math.Round(targetDip * dpi.DpiScaleX));
		double invScaleX = targetDip / px;
		double invScaleY = targetDip / px;

		dc.PushTransform(new ScaleTransform(invScaleX, invScaleY));

		if (px <= 24) {
			RenderSmallOpticalTier(dc, px);
		} else {
			RenderStandardOpticalTier(dc, px);
		}

		dc.Pop();
	}

	private static void RenderSmallOpticalTier(DrawingContext dc, int box) {
		double rad = box <= 18 ? 4.0 : 5.0;
		RectangleGeometry baseGeo = new(new Rect(0, 0, box, box), rad, rad);

		dc.DrawGeometry(BaseGradient, null, baseGeo);
		dc.PushClip(baseGeo);

		int headH = box <= 18 ? 5 : 6;
		dc.DrawRectangle(HeaderBrush, null, new Rect(0, 0, box, headH));
		dc.DrawRectangle(HeaderSepBrush, null, new Rect(0, headH, box, 1));

		int inPadX = 3;
		int inLeft = inPadX;
		int inW = Math.Max(6, box - (inPadX * 2));
		int gapX = inW <= 10 ? 1 : 2;
		int c1W = Math.Max(3, (int)Math.Round((inW - gapX) * 0.36));
		if (c1W == 3 && inW >= 12) {
			c1W = 4;
		}
		int c2W = Math.Max(3, inW - gapX - c1W);
		int c2X = inLeft + c1W + gapX;

		int hpH = box <= 16 ? 1 : 2;
		int hpY = (headH - hpH) / 2;
		double hcr = hpH <= 1 ? 0.4 : 0.75;
		dc.DrawRoundedRectangle(HeaderPillBrush, null, new Rect(inLeft, hpY, c1W, hpH), hcr, hcr);
		dc.DrawRoundedRectangle(WhiteCellBrush, null, new Rect(c2X, hpY, c2W, hpH), hcr, hcr);

		int gapY = box <= 16 ? 1 : 2;
		int availH = Math.Max(6, box - headH - 1);
		int rowH = box <= 18 ? 3 : 4;
		int totalRowsH = (rowH * 2) + gapY;
		int bodyTop = headH + 1 + Math.Max(1, (availH - totalRowsH) / 2);
		int r2Y = bodyTop + rowH + gapY;
		double cr = rowH <= 3 ? 0.8 : 1.1;

		dc.DrawRoundedRectangle(MintCellBrush, null, new Rect(inLeft, bodyTop, c1W, rowH), cr, cr);
		dc.DrawRoundedRectangle(WhiteCellBrush, null, new Rect(c2X, bodyTop, c2W, rowH), cr, cr);

		dc.DrawRoundedRectangle(ActiveRowBrush, null, new Rect(inLeft, r2Y, c1W, rowH), cr, cr);
		dc.DrawRoundedRectangle(ActiveRowBrush, null, new Rect(c2X, r2Y, c2W, rowH), cr, cr);

		dc.Pop();

		Pen rimPen = new(RimGradient, 1.0);
		RectangleGeometry rimGeo = new(new Rect(0.5, 0.5, box - 1.0, box - 1.0), rad - 0.5, rad - 0.5);
		dc.DrawGeometry(null, rimPen, rimGeo);
	}

	private static void RenderStandardOpticalTier(DrawingContext dc, int box) {
		double rad = Math.Round(box * 0.215);
		RectangleGeometry baseGeo = new(new Rect(0, 0, box, box), rad, rad);

		dc.DrawGeometry(BaseGradient, null, baseGeo);
		dc.PushClip(baseGeo);

		int headH = (int)Math.Round(box * 0.265);
		int sepH = Math.Max(1, (int)Math.Round(box / 96.0));
		dc.DrawRectangle(HeaderBrush, null, new Rect(0, 0, box, headH));
		dc.DrawRectangle(HeaderSepBrush, null, new Rect(0, headH, box, sepH));

		int inPadX = Math.Max(4, (int)Math.Round(box * 0.148));
		int inLeft = inPadX;
		int inW = box - (inPadX * 2);
		int gapX = Math.Max(2, (int)Math.Round(box * 0.068));
		int c1W = (int)Math.Round((inW - gapX) * 0.335);
		int c2W = inW - gapX - c1W;
		int c2X = inLeft + c1W + gapX;

		int hpH = Math.Max(2, (int)Math.Round(headH * 0.25));
		int hpY = (headH - hpH) / 2;
		double hcr = Math.Min(hpH * 0.45, Math.Max(1.0, hpH * 0.42));
		dc.DrawRoundedRectangle(HeaderPillBrush, null, new Rect(inLeft, hpY, c1W, hpH), hcr, hcr);
		dc.DrawRoundedRectangle(WhiteCellBrush, null, new Rect(c2X, hpY, c2W, hpH), hcr, hcr);

		int availBodyH = box - headH - sepH;
		int gapY = Math.Max(2, (int)Math.Round(box * 0.062));
		int rowH = Math.Max(3, (int)Math.Round(box * 0.122));
		while (((rowH * 3) + (gapY * 2)) > (availBodyH - 4) && rowH > 3) {
			rowH--;
		}

		int totalRowsH = (rowH * 3) + (gapY * 2);
		int bodyTop = headH + sepH + ((availBodyH - totalRowsH) / 2);
		double cr = Math.Max(1.2, Math.Round(rowH * 0.28, 1));

		int y0 = bodyTop;
		int y1 = y0 + rowH + gapY;
		int y2 = y1 + rowH + gapY;

		dc.DrawRoundedRectangle(MintCellBrush, null, new Rect(inLeft, y0, c1W, rowH), cr, cr);
		dc.DrawRoundedRectangle(WhiteCellBrush, null, new Rect(c2X, y0, c2W, rowH), cr, cr);

		dc.DrawRoundedRectangle(ActiveRowBrush, null, new Rect(inLeft, y1, c1W, rowH), cr, cr);
		dc.DrawRoundedRectangle(ActiveRowBrush, null, new Rect(c2X, y1, c2W, rowH), cr, cr);

		dc.DrawRoundedRectangle(MintCellBrush, null, new Rect(inLeft, y2, c1W, rowH), cr, cr);
		dc.DrawRoundedRectangle(WhiteCellBrush, null, new Rect(c2X, y2, c2W, rowH), cr, cr);

		dc.Pop();

		double rimThickness = Math.Max(1.0, Math.Round(box / 96.0));
		double halfRim = rimThickness / 2.0;
		Pen rimPen = new(RimGradient, rimThickness);
		RectangleGeometry rimGeo = new(
			new Rect(halfRim, halfRim, box - rimThickness, box - rimThickness),
			Math.Max(1.0, rad - halfRim),
			Math.Max(1.0, rad - halfRim)
		);
		dc.DrawGeometry(null, rimPen, rimGeo);
	}
}
