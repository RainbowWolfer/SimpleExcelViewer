namespace SimpleExcelViewer;

public static class AppConfig {
	public const string AppName = "SimpleExcelViewer";
	public const string DisplayAppName = "Simple Excel Viewer";

	public const string ProjectRepositoryURL = @"https://github.com/RainbowWolfer/SimpleExcelViewer";
	public const string GithubURL = @"https://github.com/RainbowWolfer";

	public static bool IsRelease {
		get {
#if RELEASE
			return true;
#else
			return false;
#endif
		}
	}

	public static IReadOnlySet<string> ValidExtensionsSet { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
		".csv",
		".tsv",
		".txt",
		".xlsx",
		".xls",
		".xlsb",
	};

	public static readonly string[] ValidExtensionsWithoutDot = [
		"csv",
		"tsv",
		"txt",
		"xlsx",
		"xls",
		"xlsb",
	];

	public static string ValidFileFilterString { get; } = string.Join(separator: "|", value: [
		"All Supported Tables (*.csv;*.tsv;*.xlsx;*.xls;*.xlsb;*.txt)|*.csv;*.tsv;*.xlsx;*.xls;*.xlsb;*.txt",
		"CSV / TSV Files (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt",
		"Excel Workbooks (*.xlsx;*.xls;*.xlsb)|*.xlsx;*.xls;*.xlsb",
		"All Files (*.*)|*.*",
	]);
}