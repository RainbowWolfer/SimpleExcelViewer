using System.Globalization;
using System.Windows.Data;

namespace SimpleExcelViewer.Converters;

internal class FileSizeConverter : IValueConverter {
	private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

	public static string Format(long bytes) {
		double size = Math.Max(0, bytes);
		int unit = 0;
		while (size >= 1024 && unit < Units.Length - 1) {
			size /= 1024;
			unit++;
		}
		return unit == 0 ? $"{bytes:N0} B" : $"{size:0.##} {Units[unit]}";
	}

	public object Convert(object value, Type targetType, object parameter, CultureInfo culture) {
		if (value is not long bytes) {
			return value;
		}
		return Format(bytes);
	}

	public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) {
		throw new NotSupportedException();
	}
}
