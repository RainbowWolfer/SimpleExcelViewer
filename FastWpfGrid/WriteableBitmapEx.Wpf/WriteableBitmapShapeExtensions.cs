namespace System.Windows.Media.Imaging;

internal static unsafe partial class WriteableBitmapExtensions {
	public static void DrawRectangle(this WriteableBitmap bmp, int x1, int y1, int x2, int y2, Color color) {
		bmp.DrawRectangle(x1, y1, x2, y2, ConvertColor(color));
	}

	public static void DrawRectangle(this WriteableBitmap bmp, int x1, int y1, int x2, int y2, int color) {
		using BitmapContext context = bmp.GetBitmapContext();
		DrawRectangleContext(context, x1, y1, x2, y2, color);
	}

	public static void DrawRectangleContext(BitmapContext context, int x1, int y1, int x2, int y2, int color) {
		int w = context.Width;
		int h = context.Height;
		int* pixels = context.Pixels;

		if ((x1 < 0 && x2 < 0) || (y1 < 0 && y2 < 0) || (x1 >= w && x2 >= w) || (y1 >= h && y2 >= h)) {
			return;
		}

		if (x1 < 0) { x1 = 0; }
		if (y1 < 0) { y1 = 0; }
		if (x2 < 0) { x2 = 0; }
		if (y2 < 0) { y2 = 0; }
		if (x1 >= w) { x1 = w - 1; }
		if (y1 >= h) { y1 = h - 1; }
		if (x2 >= w) { x2 = w - 1; }
		if (y2 >= h) { y2 = h - 1; }

		if (x2 < x1 || y2 < y1) {
			return;
		}

		int len = x2 - x1 + 1;
		int startY = y1 * w;
		int endY = y2 * w;

		new Span<int>(pixels + startY + x1, len).Fill(color);
		if (y2 > y1) {
			new Span<int>(pixels + endY + x1, len).Fill(color);
		}

		int leftOffset = startY + x1 + w;
		int rightOffset = startY + x2 + w;
		int bottomLimit = endY + x2 - w;
		while (rightOffset <= bottomLimit) {
			pixels[leftOffset] = color;
			pixels[rightOffset] = color;
			leftOffset += w;
			rightOffset += w;
		}
	}
}