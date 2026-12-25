using SimpleExcelViewer.Localization;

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
		".jsonl",
		".ndjson",
	};

	public static readonly string[] ValidExtensionsWithoutDot = [
		"csv",
		"tsv",
		"txt",
		"xlsx",
		"xls",
		"xlsb",
		"jsonl",
		"ndjson",
	];

	public static string GetFileFilterString() => string.Join("|", [
		$"{L.Get("FileFilter_AllSupported")} (*.csv;*.tsv;*.xlsx;*.xls;*.xlsb;*.jsonl;*.ndjson;*.txt)|*.csv;*.tsv;*.xlsx;*.xls;*.xlsb;*.jsonl;*.ndjson;*.txt",
		$"{L.Get("FileFilter_Csv")} (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt",
		$"{L.Get("FileFilter_Excel")} (*.xlsx;*.xls;*.xlsb)|*.xlsx;*.xls;*.xlsb",
		$"{L.Get("FileFilter_JsonLines")} (*.jsonl;*.ndjson)|*.jsonl;*.ndjson",
		$"{L.Get("FileFilter_All")} (*.*)|*.*",
	]);
}
