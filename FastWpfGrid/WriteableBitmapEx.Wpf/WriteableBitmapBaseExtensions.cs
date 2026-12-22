namespace System.Windows.Media.Imaging;

internal static unsafe partial class WriteableBitmapExtensions {
	internal const int SizeOfArgb = 4;

	public static int ConvertColor(Color color) {
		int col = 0;
		if (color.A != 0) {
			if (color.A == 255) {
				return (255 << 24) | (color.R << 16) | (color.G << 8) | color.B;
			}
			int a = color.A + 1;
			col = (color.A << 24)
				| ((byte)((color.R * a) >> 8) << 16)
				| ((byte)((color.G * a) >> 8) << 8)
				| ((byte)((color.B * a) >> 8));
		}
		return col;
	}

	public static void Clear(this WriteableBitmap bmp, Color color) {
		using BitmapContext context = bmp.GetBitmapContext();
		ClearContext(context, color);
	}

	public static void ClearContext(BitmapContext context, Color color) {
		int col = ConvertColor(color);
		int total = context.Width * context.Height;
		if (total > 0) {
			new Span<int>(context.Pixels, total).Fill(col);
		}
	}

	public static void Clear(this WriteableBitmap bmp) {
		using BitmapContext context = bmp.GetBitmapContext();
		context.Clear();
	}
}