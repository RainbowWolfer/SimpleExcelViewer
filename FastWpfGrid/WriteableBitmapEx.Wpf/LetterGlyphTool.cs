using System.Collections.Generic;
using System.Drawing;

namespace System.Windows.Media.Imaging;

internal static class LetterGlyphTool {
	public static readonly Dictionary<PortableFontDesc, GlyphFont> FontCache = [];

	public static unsafe void DrawLetter(this BitmapContext context, int x0, int y0, IntRect cliprect, Color fontColor, GrayScaleLetterGlyph glyph) {
		if (glyph.Items == null || glyph.Items.Length == 0) {
			return;
		}

		int w = context.Width;
		int h = context.Height;
		int* pixels = context.Pixels;

		int fr = fontColor.R;
		int fg = fontColor.G;
		int fb = fontColor.B;

		int xmin = Math.Max(0, cliprect.Left);
		int ymin = Math.Max(0, cliprect.Top);
		int xmax = Math.Min(w - 1, cliprect.Right);
		int ymax = Math.Min(h - 1, cliprect.Bottom);

		if (x0 > xmax || y0 > ymax || x0 + glyph.Width < xmin || y0 + glyph.Height < ymin) {
			return;
		}

		fixed (GrayScaleLetterGlyph.Item* items = glyph.Items) {
			int itemCount = glyph.Items.Length;
			GrayScaleLetterGlyph.Item* currentItem = items;

			if (x0 >= xmin && y0 >= ymin && x0 + glyph.Width <= xmax && y0 + glyph.Height <= ymax) {
				for (int i = 0; i < itemCount; i++, currentItem++) {
					int idx = ((y0 + currentItem->Y) * w) + x0 + currentItem->X;
					int alpha = currentItem->Alpha;
					int color = pixels[idx];
					int r = (color >> 16) & 0xFF;
					int g = (color >> 8) & 0xFF;
					int b = color & 0xFF;

					r = (((r << 12) + ((fr - r) * alpha)) >> 12) & 0xFF;
					g = (((g << 12) + ((fg - g) * alpha)) >> 12) & 0xFF;
					b = (((b << 12) + ((fb - b) * alpha)) >> 12) & 0xFF;

					pixels[idx] = (0xFF << 24) | (r << 16) | (g << 8) | b;
				}
			} else {
				for (int i = 0; i < itemCount; i++, currentItem++) {
					int x = x0 + currentItem->X;
					int y = y0 + currentItem->Y;
					if (x < xmin || y < ymin || x > xmax || y > ymax) {
						continue;
					}
					int idx = (y * w) + x;
					int alpha = currentItem->Alpha;
					int color = pixels[idx];
					int r = (color >> 16) & 0xFF;
					int g = (color >> 8) & 0xFF;
					int b = color & 0xFF;

					r = (((r << 12) + ((fr - r) * alpha)) >> 12) & 0xFF;
					g = (((g << 12) + ((fg - g) * alpha)) >> 12) & 0xFF;
					b = (((b << 12) + ((fb - b) * alpha)) >> 12) & 0xFF;

					pixels[idx] = (0xFF << 24) | (r << 16) | (g << 8) | b;
				}
			}
		}
	}

	public static unsafe void DrawLetter(this BitmapContext context, int x0, int y0, IntRect cliprect, ClearTypeLetterGlyph glyph) {
		if (glyph.Items == null || glyph.Items.Length == 0) {
			return;
		}

		int w = context.Width;
		int h = context.Height;
		int* pixels = context.Pixels;

		int xmin = Math.Max(0, cliprect.Left);
		int ymin = Math.Max(0, cliprect.Top);
		int xmax = Math.Min(w - 1, cliprect.Right);
		int ymax = Math.Min(h - 1, cliprect.Bottom);

		if (x0 > xmax || y0 > ymax || x0 + glyph.Width < xmin || y0 + glyph.Height < ymin) {
			return;
		}

		fixed (ClearTypeLetterGlyph.Item* items = glyph.Items) {
			int itemCount = glyph.Items.Length;
			ClearTypeLetterGlyph.Item* currentItem = items;

			if (x0 >= xmin && y0 >= ymin && x0 + glyph.Width <= xmax && y0 + glyph.Height <= ymax) {
				for (int i = 0; i < itemCount; i++, currentItem++) {
					pixels[((y0 + currentItem->Y) * w) + x0 + currentItem->X] = currentItem->Color;
				}
			} else {
				for (int i = 0; i < itemCount; i++, currentItem++) {
					int x = x0 + currentItem->X;
					int y = y0 + currentItem->Y;
					if (x < xmin || y < ymin || x > xmax || y > ymax) {
						continue;
					}
					pixels[(y * w) + x] = currentItem->Color;
				}
			}
		}
	}

	public static int DrawStringContext(
		BitmapContext context,
		int x0,
		int y0,
		IntRect cliprect,
		Color fontColor,
		Color? bgColor,
		GlyphFont font,
		ReadOnlySpan<char> text
	) {
		if (text.IsEmpty) {
			return 0;
		}

		int dx = 0;
		int dy = 0;
		int textwi = 0;

		if (font.IsClearType) {
			Color bg = bgColor ?? Colors.White;
			for (int i = 0; i < text.Length; i++) {
				char ch = text[i];
				if (ch == '\n') {
					if (dx > textwi) {
						textwi = dx;
					}
					dx = 0;
					dy += font.LineHeight;
					continue;
				}
				if (ch == '\r') {
					continue;
				}
				if (x0 + dx > cliprect.Right) {
					continue;
				}

				ClearTypeLetterGlyph? letter = font.GetClearTypeLetter(ch, fontColor, bg);
				if (letter == null) {
					continue;
				}
				context.DrawLetter(x0 + dx, y0 + dy, cliprect, letter);
				dx += letter.Width;
			}
		} else {
			for (int i = 0; i < text.Length; i++) {
				char ch = text[i];
				if (ch == '\n') {
					if (dx > textwi) {
						textwi = dx;
					}
					dx = 0;
					dy += font.LineHeight;
					continue;
				}
				if (ch == '\r') {
					continue;
				}
				if (x0 + dx > cliprect.Right) {
					continue;
				}

				GrayScaleLetterGlyph? letter = font.GetGrayScaleLetter(ch);
				if (letter == null) {
					continue;
				}
				context.DrawLetter(x0 + dx, y0 + dy, cliprect, fontColor, letter);
				dx += letter.Width;
			}
		}

		if (dx > textwi) {
			textwi = dx;
		}
		return textwi;
	}

	public static GlyphFont GetFont(PortableFontDesc typeface) {
		lock (FontCache) {
			if (FontCache.TryGetValue(typeface, out GlyphFont? value)) {
				return value;
			}
		}

		System.Drawing.FontStyle fontFlags = System.Drawing.FontStyle.Regular;
		if (typeface.IsItalic) {
			fontFlags |= System.Drawing.FontStyle.Italic;
		}
		if (typeface.IsBold) {
			fontFlags |= System.Drawing.FontStyle.Bold;
		}

		GlyphFont font = new() {
			Typeface = new Typeface(
				new FontFamily(typeface.FontName),
				typeface.IsItalic ? FontStyles.Italic : FontStyles.Normal,
				typeface.IsBold ? FontWeights.Bold : FontWeights.Normal,
				FontStretches.Normal
			),
			EmSize = typeface.EmSize,
			Font = new Font(typeface.FontName, typeface.EmSize * 76.0f / 92.0f, fontFlags),
			IsClearType = typeface.IsClearType,
		};
		font.Typeface.TryGetGlyphTypeface(out font.GlyphTypeface);
		lock (FontCache) {
			FontCache[typeface] = font;
		}
		return font;
	}
}

internal readonly struct ColorGlyphKey(int packedFontColor, int packedBgColor, char ch) : IEquatable<ColorGlyphKey> {
	public readonly int FontColor = packedFontColor;
	public readonly int BackgroundColor = packedBgColor;
	public readonly char Char = ch;

	public static int Pack(Color c) => (c.A << 24) | (c.R << 16) | (c.G << 8) | c.B;

	public bool Equals(ColorGlyphKey other) => FontColor == other.FontColor && BackgroundColor == other.BackgroundColor && Char == other.Char;

	public override bool Equals(object? obj) => obj is ColorGlyphKey key && Equals(key);

	public override int GetHashCode() => HashCode.Combine(FontColor, BackgroundColor, Char);
}

internal class GlyphFont {
	public readonly Dictionary<char, GrayScaleLetterGlyph?> Glyphs = [];
	public readonly Dictionary<ColorGlyphKey, ClearTypeLetterGlyph?> ColorGlyphs = [];
	private readonly GrayScaleLetterGlyph?[] _asciiGrayCache = new GrayScaleLetterGlyph?[128];
	private readonly bool[] _asciiGrayLoaded = new bool[128];

	// 针对表格最常见的黑字白底 ASCII 测量与绘制一级无锁缓存
	private static readonly int BlackPacked = ColorGlyphKey.Pack(Colors.Black);
	private static readonly int WhitePacked = ColorGlyphKey.Pack(Colors.White);
	private readonly ClearTypeLetterGlyph?[] _asciiBlackOnWhiteCache = new ClearTypeLetterGlyph?[128];
	private readonly bool[] _asciiBlackOnWhiteLoaded = new bool[128];

	public Typeface Typeface = null!;
	public double EmSize;
	public GlyphTypeface GlyphTypeface = null!;
	public Font Font = null!;
	public bool IsClearType;

	public GrayScaleLetterGlyph? GetGrayScaleLetter(char ch) {
		if (ch < 128 && _asciiGrayLoaded[ch]) {
			return _asciiGrayCache[ch];
		}

		lock (Glyphs) {
			if (!Glyphs.TryGetValue(ch, out GrayScaleLetterGlyph? glyph)) {
				glyph = GrayScaleLetterGlyph.CreateGlyph(Typeface, GlyphTypeface, EmSize, ch);
				Glyphs[ch] = glyph;
			}
			if (ch < 128) {
				_asciiGrayCache[ch] = glyph;
				_asciiGrayLoaded[ch] = true;
			}
			return glyph;
		}
	}

	public ClearTypeLetterGlyph? GetClearTypeLetter(char ch, Color fontColor, Color bgColor) {
		int fgPacked = ColorGlyphKey.Pack(fontColor);
		int bgPacked = ColorGlyphKey.Pack(bgColor);

		if (ch < 128 && fgPacked == BlackPacked && bgPacked == WhitePacked && _asciiBlackOnWhiteLoaded[ch]) {
			return _asciiBlackOnWhiteCache[ch];
		}

		ColorGlyphKey key = new(fgPacked, bgPacked, ch);
		lock (ColorGlyphs) {
			if (!ColorGlyphs.TryGetValue(key, out ClearTypeLetterGlyph? glyph)) {
				glyph = ClearTypeLetterGlyph.CreateGlyph(GlyphTypeface, Font, EmSize, ch, fontColor, bgColor);
				ColorGlyphs[key] = glyph;
			}
			if (ch < 128 && fgPacked == BlackPacked && bgPacked == WhitePacked) {
				_asciiBlackOnWhiteCache[ch] = glyph;
				_asciiBlackOnWhiteLoaded[ch] = true;
			}
			return glyph;
		}
	}

	public int GetTextWidth(ReadOnlySpan<char> text, int? maxSize = null) {
		if (text.IsEmpty) {
			return 0;
		}

		int maxLineWidth = 0;
		int curLineWidth = 0;

		for (int i = 0; i < text.Length; i++) {
			char ch = text[i];
			if (ch == '\n') {
				if (curLineWidth > maxLineWidth) {
					maxLineWidth = curLineWidth;
				}
				curLineWidth = 0;
				continue;
			}
			if (ch == '\r') {
				continue;
			}

			if (IsClearType) {
				ClearTypeLetterGlyph? letter = GetClearTypeLetter(ch, Colors.Black, Colors.White);
				if (letter != null) {
					curLineWidth += letter.Width;
				}
			} else {
				GrayScaleLetterGlyph? letter = GetGrayScaleLetter(ch);
				if (letter != null) {
					curLineWidth += letter.Width;
				}
			}

			if (maxSize.HasValue && (maxLineWidth >= maxSize.Value || curLineWidth >= maxSize.Value)) {
				return maxSize.Value;
			}
		}

		if (curLineWidth > maxLineWidth) {
			maxLineWidth = curLineWidth;
		}
		return maxLineWidth;
	}

	public int GetTextHeight(string? text) {
		if (string.IsNullOrEmpty(text)) {
			return 0;
		}
		int lines = MemoryExtensions.Count(text.AsSpan(), '\n') + 1;
		return lines * LineHeight;
	}

	public int TextHeight => (int)Math.Ceiling(GlyphTypeface.Height * EmSize * DpiDetector.DpiYKoef);

	public int LineHeight {
		get {
			if (!IsClearType) {
				return TextHeight;
			}
			float dpi = (float)(DpiDetector.DpiYKoef * 96.0);
			int height = (int)Math.Ceiling(Font.GetHeight(dpi));
			return height < 1 ? 1 : height;
		}
	}
}