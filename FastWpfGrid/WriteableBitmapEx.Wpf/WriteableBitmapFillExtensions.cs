namespace System.Windows.Media.Imaging;

internal static unsafe partial class WriteableBitmapExtensions {
	public static void FillRectangle(this WriteableBitmap bmp, int x1, int y1, int x2, int y2, Color color) {
		bmp.FillRectangle(x1, y1, x2, y2, ConvertColor(color));
	}

	public static void FillRectangle(this WriteableBitmap bmp, int x1, int y1, int x2, int y2, int color, bool doAlphaBlend = false) {
		using BitmapContext context = bmp.GetBitmapContext();
		FillRectangleContext(context, x1, y1, x2, y2, color, doAlphaBlend);
	}

	public static void FillRectangleContext(BitmapContext context, int x1, int y1, int x2, int y2, int color, bool doAlphaBlend = false) {
		int w = context.Width;
		int h = context.Height;

		if ((x1 < 0 && x2 < 0) || (y1 < 0 && y2 < 0) || (x1 >= w && x2 >= w) || (y1 >= h && y2 >= h)) {
			return;
		}

		if (x1 < 0) { x1 = 0; }
		if (y1 < 0) { y1 = 0; }
		if (x2 < 0) { x2 = 0; }
		if (y2 < 0) { y2 = 0; }
		if (x1 >= w) { x1 = w - 1; }
		if (y1 >= h) { y1 = h - 1; }
		if (x2 > w) { x2 = w; }
		if (y2 > h) { y2 = h; }

		if (y1 > y2) {
			(y1, y2) = (y2, y1);
		}
		if (x2 <= x1 || y2 <= y1) {
			return;
		}

		int sa = (color >> 24) & 0xff;
		bool noBlending = !doAlphaBlend || sa == 255;
		int* pixels = context.Pixels;
		int len = x2 - x1;

		if (noBlending) {
			int rowOffset = (y1 * w) + x1;
			for (int y = y1; y < y2; y++, rowOffset += w) {
				new Span<int>(pixels + rowOffset, len).Fill(color);
			}
			return;
		}

		int sr = (color >> 16) & 0xff;
		int sg = (color >> 8) & 0xff;
		int sb = color & 0xff;

		int offset = (y1 * w) + x1;
		for (int y = y1; y < y2; y++, offset += w) {
			for (int i = 0; i < len; i++) {
				int idx = offset + i;
				pixels[idx] = AlphaBlendColors(pixels[idx], sa, sr, sg, sb);
			}
		}
	}

	private static int AlphaBlendColors(int destPixel, int sa, int sr, int sg, int sb) {
		int da = (destPixel >> 24) & 0xff;
		int dr = (destPixel >> 16) & 0xff;
		int dg = (destPixel >> 8) & 0xff;
		int db = destPixel & 0xff;

		int inv = 255 - sa;
		return ((sa + ((da * inv * 0x8081) >> 23)) << 24)
			| ((sr + ((dr * inv * 0x8081) >> 23)) << 16)
			| ((sg + ((dg * inv * 0x8081) >> 23)) << 8)
			| (sb + ((db * inv * 0x8081) >> 23));
	}
}