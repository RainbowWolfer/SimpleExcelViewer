namespace System.Windows.Media.Imaging;

internal static class ScrollingTool {
	public static void ScrollY(this WriteableBitmap bmp, int dy, IntRect rect, Color? background = null) {
		using BitmapContext context = bmp.GetBitmapContext();
		ScrollYContext(context, dy, rect, background ?? Colors.White);
	}

	public static unsafe void ScrollYContext(BitmapContext context, int dy, IntRect rect, Color background) {
		int bgcolor = WriteableBitmapExtensions.ConvertColor(background);
		int w = context.Width;
		int h = context.Height;
		int* pixels = context.Pixels;
		int xmin = Math.Max(0, rect.Left);
		int ymin = Math.Max(0, rect.Top);
		int xmax = Math.Min(w - 1, rect.Right);
		int ymax = Math.Min(h - 1, rect.Bottom);

		int xcnt = xmax - xmin + 1;
		if (xcnt <= 0 || ymax < ymin) {
			return;
		}

		if (dy > 0) {
			for (int y = ymax; y >= ymin + dy; y--) {
				int ysrc = y - dy;
				if (ysrc >= ymin && ysrc <= ymax) {
					NativeMethods.memcpy(pixels + (y * w) + xmin, pixels + (ysrc * w) + xmin, xcnt * 4);
				}
			}
			int bottom = Math.Min(ymax + 1, ymin + dy);
			WriteableBitmapExtensions.FillRectangleContext(context, xmin, ymin, xmax + 1, bottom, bgcolor);
		} else if (dy < 0) {
			for (int y = ymin; y <= ymax + dy; y++) {
				int ysrc = y - dy;
				if (ysrc >= ymin && ysrc <= ymax) {
					NativeMethods.memcpy(pixels + (y * w) + xmin, pixels + (ysrc * w) + xmin, xcnt * 4);
				}
			}
			int top = Math.Max(ymin, ymax + dy + 1);
			WriteableBitmapExtensions.FillRectangleContext(context, xmin, top, xmax + 1, ymax + 1, bgcolor);
		}
	}

	public static void ScrollX(this WriteableBitmap bmp, int dx, IntRect rect, Color? background = null) {
		using BitmapContext context = bmp.GetBitmapContext();
		ScrollXContext(context, dx, rect, background ?? Colors.White);
	}

	public static unsafe void ScrollXContext(BitmapContext context, int dx, IntRect rect, Color background) {
		int bgcolor = WriteableBitmapExtensions.ConvertColor(background);
		int w = context.Width;
		int h = context.Height;
		int* pixels = context.Pixels;
		int xmin = Math.Max(0, rect.Left);
		int ymin = Math.Max(0, rect.Top);
		int xmax = Math.Min(w - 1, rect.Right);
		int ymax = Math.Min(h - 1, rect.Bottom);

		if (ymax < ymin || xmax < xmin) {
			return;
		}

		int xcnt = xmax - xmin + 1;
		int srcx = xmin;
		int dstx = xmin;
		if (dx < 0) {
			xcnt += dx;
			dstx = xmin;
			srcx = xmin - dx;
		} else if (dx > 0) {
			xcnt -= dx;
			srcx = xmin;
			dstx = xmin + dx;
		}

		if (xcnt <= 0) {
			if (dx != 0) {
				WriteableBitmapExtensions.FillRectangleContext(context, xmin, ymin, xmax + 1, ymax + 1, bgcolor);
			}
			return;
		}

		int* yptr = pixels + (w * ymin);
		for (int y = ymin; y <= ymax; y++, yptr += w) {
			NativeMethods.memcpy(yptr + dstx, yptr + srcx, xcnt * 4);
		}

		if (dx < 0) {
			int left = Math.Max(xmin, xmax + dx + 1);
			WriteableBitmapExtensions.FillRectangleContext(context, left, ymin, xmax + 1, ymax + 1, bgcolor);
		} else if (dx > 0) {
			int right = Math.Min(xmax + 1, xmin + dx);
			WriteableBitmapExtensions.FillRectangleContext(context, xmin, ymin, right, ymax + 1, bgcolor);
		}
	}
}
