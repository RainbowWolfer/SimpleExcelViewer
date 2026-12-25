using System.Diagnostics;
using System.IO;

namespace SimpleExcelViewer.Configs;

public sealed class AppFolderConfig {
	public static AppFolderConfig Instance { get; } = new();

	private bool dataFolderEnsured;

	public string AppFolder => AppContext.BaseDirectory;
	public string LocalAppFolder { get; }
	public string DataFolder { get; }
	public string LogsFolder { get; }

	public string RecentFilesConfigFilePath { get; }
	public string AppSettingsFilePath { get; }
	public string RegexConfigFilePath { get; }
	public string SessionFilePath { get; }

	private AppFolderConfig() {
		string localRoot = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		LocalAppFolder = Path.Combine(localRoot, "RainbowWolfer", AppConfig.AppName);
		DataFolder = Path.Combine(LocalAppFolder, "Data");
		LogsFolder = Path.Combine(LocalAppFolder, "Logs");

		RecentFilesConfigFilePath = Path.Combine(DataFolder, "RecentFiles.json");
		AppSettingsFilePath = Path.Combine(DataFolder, "AppSettings.json");
		RegexConfigFilePath = Path.Combine(DataFolder, "RegexConfig.json");
		SessionFilePath = Path.Combine(DataFolder, "Session.json");
	}

	public void EnsureDataFolder() {
		if (dataFolderEnsured) {
			return;
		}
		try {
			_ = Directory.CreateDirectory(DataFolder);
			dataFolderEnsured = true;
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		}
	}
}
