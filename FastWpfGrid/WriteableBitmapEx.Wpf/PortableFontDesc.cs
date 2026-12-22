namespace System.Windows.Media.Imaging;

internal class PortableFontDesc(string name = "Arial", int emsize = 12, bool isbold = false, bool isitalic = false, bool cleartype = false) {
	public readonly string FontName = name;
	public readonly int EmSize = emsize;
	public readonly bool IsBold = isbold;
	public readonly bool IsItalic = isitalic;
	public readonly bool IsClearType = cleartype;

	public override int GetHashCode() => HashCode.Combine(FontName, EmSize, IsBold, IsItalic, IsClearType);

	public override bool Equals(object? obj) {
		if (obj is not PortableFontDesc other) {
			return false;
		}
		return FontName == other.FontName && EmSize == other.EmSize && IsBold == other.IsBold && IsItalic == other.IsItalic && IsClearType == other.IsClearType;
	}
}