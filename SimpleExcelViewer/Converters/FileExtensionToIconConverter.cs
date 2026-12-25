using RW.Icons;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;

namespace SimpleExcelViewer.Converters;

/// <summary>
/// 根据文件路径扩展名返回对应的 RW.Icons 文件类型图标与语义前景色画刷：
/// - .xlsx / .xls / .xlsb -> DocumentTable_Regular（翠绿）
/// - .csv  / .tsv         -> TableSimple_Regular（青蓝）
/// - .jsonl / .ndjson     -> Braces_Regular（琥珀）
/// - .txt  / 其他         -> DocumentText_Regular（中性次级字色）
/// </summary>
internal sealed class FileExtensionToIconConverter : IValueConverter {
	public object Convert(object value, Type targetType, object parameter, CultureInfo culture) {
		string ext = Path.GetExtension(value as string ?? string.Empty);
		return ext.ToLowerInvariant() switch {
			".xlsx" or ".xls" or ".xlsb" => IconNameEnum.DocumentTable_Regular,
			".csv" or ".tsv" => IconNameEnum.TableSimple_Regular,
			".jsonl" or ".ndjson" => IconNameEnum.Braces_Regular,
			_ => IconNameEnum.DocumentText_Regular,
		};
	}

	public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) {
		throw new NotSupportedException();
	}
}

/// <summary>
/// values[0] = FilePath，values[1] = ThemeManager.Instance.IsDark（主题热切换时自动重新取值）。
/// </summary>
internal sealed class FileExtensionToBrushConverter : IMultiValueConverter {
	public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture) {
		string ext = values.Length > 0 ? Path.GetExtension(values[0] as string ?? string.Empty) : string.Empty;
		string brushKey = ext.ToLowerInvariant() switch {
			".xlsx" or ".xls" or ".xlsb" => "Brush.FileIcon.Excel",
			".csv" or ".tsv" => "Brush.FileIcon.Delimited",
			".jsonl" or ".ndjson" => "Brush.FileIcon.Json",
			_ => "Brush.Text.Tertiary",
		};
		return Application.Current?.TryFindResource(brushKey);
	}

	public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) {
		throw new NotSupportedException();
	}
}
