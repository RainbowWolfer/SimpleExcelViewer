using RW.Base.WPF.Configs;
using RW.Base.WPF.Interfaces;
using System.IO;

namespace SimpleExcelViewer.Configs;

public class AppFolderConfig(IAppManager appManager) : FolderConfig(appManager) {

	public string RecentFilesConfigFilePath => Path.Combine(DataFolder, "RecentFiles.json");
	public string AppSettingsFilePath => Path.Combine(DataFolder, "AppSettings.json");
	public string RegexConfigFilePath => Path.Combine(DataFolder, "RegexConfig.json");
	public string SessionFilePath => Path.Combine(DataFolder, "Session.json");

}
