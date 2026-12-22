namespace System.Windows.Media.Imaging;

internal struct IntRect {
	public int Left, Top, Right, Bottom;

	public readonly int Width {
		get => Right - Left + 1;
	}

	public readonly int Height {
		get => Bottom - Top + 1;
	}

	public IntPoint TopLeft {
		readonly get => new(Left, Top);
		set {
			Left = value.X;
			Top = value.Y;
		}
	}

	public IntPoint BottomRight {
		readonly get => new(Right, Bottom);
		set {
			Right = value.X;
			Bottom = value.Y;
		}
	}

	public readonly IntSize Size => new(Width, Height);

	public IntRect(IntPoint topLeft, IntSize size) {
		Left = topLeft.X;
		Top = topLeft.Y;
		Right = topLeft.X + size.Width - 1;
		Bottom = topLeft.Y + size.Height - 1;
	}

	public IntRect(IntPoint topLeft, IntPoint bottomRight) {
		Left = topLeft.X;
		Top = topLeft.Y;
		Right = bottomRight.X;
		Bottom = bottomRight.Y;
	}

	public readonly IntRect GrowSymmetrical(int dWidth2, int dHeight2) => new(
		new IntPoint(Left - dWidth2, Top - dHeight2),
		new IntSize(Width + (2 * dWidth2), Height + (2 * dHeight2))
	);

	public readonly Rect ToRect() => new(Left, Top, Width, Height);

	public readonly IntRect Translate(IntPoint pt) => new(TopLeft.Translate(pt), Size);

	public readonly bool Contains(Point pt) => pt.X >= Left && pt.X <= Right && pt.Y >= Top && pt.Y <= Bottom;
}

internal struct IntPoint(int x, int y) {
	public int X = x, Y = y;

	public readonly IntPoint Translate(IntPoint pt) => new(X + pt.X, Y + pt.Y);
}

internal struct IntSize(int width, int height) {
	public int Width = width, Height = height;
}

internal static partial class WriteableBitmapExtensions {
	public static void FillRectangle(this WriteableBitmap bmp, IntRect rect, Color color) {
		using BitmapContext context = bmp.GetBitmapContext();
		FillRectangleContext(context, rect, color);
	}

	public static void DrawRectangle(this WriteableBitmap bmp, IntRect rect, Color color) {
		using BitmapContext context = bmp.GetBitmapContext();
		DrawRectangleContext(context, rect, color);
	}

	public static void FillRectangleContext(BitmapContext context, IntRect rect, Color color) {
		FillRectangleContext(context, rect.Left, rect.Top, rect.Right + 1, rect.Bottom + 1, ConvertColor(color));
	}

	public static void DrawRectangleContext(BitmapContext context, IntRect rect, Color color) {
		DrawRectangleContext(context, rect.Left, rect.Top, rect.Right, rect.Bottom, ConvertColor(color));
	}
}