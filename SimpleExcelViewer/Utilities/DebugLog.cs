using SimpleExcelViewer.Configs;
using System.Diagnostics;
using System.IO;

namespace SimpleExcelViewer.Utilities;

internal static class DebugLog {
	public static void LogHandledException(Exception exception, string flag = "") {
		Debug.WriteLine($"[Handled:{flag}] {exception}");
		WriteLogFile("Handled", flag, exception);
	}

	public static void LogFatalException(Exception exception, string flag = "Fatal") {
		Debug.WriteLine($"[Fatal:{flag}] {exception}");
		WriteLogFile("Fatal", flag, exception);
	}

	private static void WriteLogFile(string category, string flag, Exception exception) {
		try {
			string dir = Path.Combine(AppFolderConfig.Instance.LogsFolder, category);
			_ = Directory.CreateDirectory(dir);
			string fileName = $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{(string.IsNullOrWhiteSpace(flag) ? category : flag)}.log";
			File.WriteAllText(Path.Combine(dir, fileName), exception.ToString());
		} catch (Exception ioEx) {
			Debug.WriteLine(ioEx);
		}
	}
}
