using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace System.Windows.Media.Imaging;

internal class ClearTypeLetterGlyph {
	public struct Item {
		public short X;
		public short Y;
		public int Color;
	}

	public char Ch;
	public int Width;
	public int Height;
	public Item[] Items = [];

	public static ClearTypeLetterGlyph CreateSpaceGlyph(GlyphTypeface glyphTypeface, double size) {
		int spaceWidth = (int)Math.Ceiling(glyphTypeface.AdvanceWidths[glyphTypeface.CharacterToGlyphMap[' ']] * size * DpiDetector.DpiXKoef);
		return new ClearTypeLetterGlyph {
			Ch = ' ',
			Height = (int)Math.Ceiling(glyphTypeface.Height * size * DpiDetector.DpiYKoef),
			Width = spaceWidth,
			Items = [],
		};
	}

	public static unsafe ClearTypeLetterGlyph? CreateGlyph(GlyphTypeface glyphTypeface, Font font, double size, char ch, Color fontColor, Color bgColor) {
		if (ch == ' ') {
			return CreateSpaceGlyph(glyphTypeface, size);
		}

		int width;
		int height;
		string text = ch.ToString();
		// GDI+ MeasureString 对极扁符号（如 '_'）可能返回偏小的高度，与 GlyphTypeface 行高取较大值避免底部像素被裁掉
		int minHeight = Math.Max(4, (int)Math.Ceiling(glyphTypeface.Height * size * DpiDetector.DpiYKoef) + 2);

		using (Bitmap bmp1 = new(1, 1, System.Drawing.Imaging.PixelFormat.Format32bppPArgb)) {
			UseScreenDpi(bmp1);
			using Graphics g = Graphics.FromImage(bmp1);
			g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
			SizeF sizef = g.MeasureString(text, font, new PointF(0, 0), StringFormat.GenericTypographic);
			width = Math.Max(1, (int)Math.Ceiling(sizef.Width));
			height = Math.Max(minHeight, (int)Math.Ceiling(sizef.Height));
		}

		if (width <= 0 || height <= 0) {
			return null;
		}

		List<Item> res = new(width * height / 3);

		using (Bitmap bmp = new(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
			UseScreenDpi(bmp);
			System.Drawing.Color fg2 = System.Drawing.Color.FromArgb(fontColor.A, fontColor.R, fontColor.G, fontColor.B);
			System.Drawing.Color bg2 = System.Drawing.Color.FromArgb(bgColor.A, bgColor.R, bgColor.G, bgColor.B);
			int bgArgb = bg2.ToArgb();

			using (SolidBrush background = new(bg2))
			using (SolidBrush foreground = new(fg2))
			using (Graphics g = Graphics.FromImage(bmp)) {
				g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
				g.FillRectangle(background, new Rectangle(0, 0, width, height));
				g.DrawString(text, font, foreground, 0, 0, StringFormat.GenericTypographic);
			}

			BitmapData data = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
			try {
				byte* scan0 = (byte*)data.Scan0;
				int stride = data.Stride;
				for (int y = 0; y < height; y++) {
					int* rowPtr = (int*)(scan0 + (y * stride));
					for (int x = 0; x < width; x++) {
						int argb = rowPtr[x];
						if (argb != bgArgb) {
							byte a = (byte)((argb >> 24) & 0xFF);
							byte r = (byte)((argb >> 16) & 0xFF);
							byte gCh = (byte)((argb >> 8) & 0xFF);
							byte b = (byte)(argb & 0xFF);
							res.Add(new Item {
								X = (short)x,
								Y = (short)y,
								Color = WriteableBitmapExtensions.ConvertColor(Color.FromArgb(a, r, gCh, b)),
							});
						}
					}
				}
			} finally {
				bmp.UnlockBits(data);
			}
		}

		return new ClearTypeLetterGlyph {
			Width = width,
			Height = height,
			Ch = ch,
			Items = [.. res],
		};
	}

	private static void UseScreenDpi(Bitmap bitmap) => bitmap.SetResolution((float)(DpiDetector.DpiXKoef * 96.0), (float)(DpiDetector.DpiYKoef * 96.0));
}