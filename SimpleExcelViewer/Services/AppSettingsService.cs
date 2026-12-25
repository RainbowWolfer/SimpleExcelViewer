using SimpleExcelViewer.Configs;
using SimpleExcelViewer.Enums;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SimpleExcelViewer.Services;

public interface IAppSettingsService {
	AppSettingsModel Model { get; }
	void LoadSettings();
	void SaveSettings();
}

public sealed class AppSettingsService : IAppSettingsService {
	public static AppSettingsService Instance { get; } = new();

	public string FilePath => AppFolderConfig.Instance.AppSettingsFilePath;
	public AppSettingsModel Model { get; private set; } = new();

	private AppSettingsService() {
	}

	public void LoadSettings() {
		try {
			string path = FilePath;
			if (!File.Exists(path)) {
				Model = new AppSettingsModel();
				return;
			}
			using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			AppSettingsModel? loaded = JsonSerializer.Deserialize(stream, AppJsonContext.Default.AppSettingsModel);
			Model = loaded ?? new AppSettingsModel();
		} catch (Exception ex) {
			Debug.WriteLine(ex);
			Model = new AppSettingsModel();
		}
	}

	public void SaveSettings() {
		try {
			AppFolderConfig.Instance.EnsureDataFolder();
			string path = FilePath;
			string tempPath = path + ".tmp";
			byte[] utf8Json = JsonSerializer.SerializeToUtf8Bytes(Model, AppJsonContext.Default.AppSettingsModel);
			File.WriteAllBytes(tempPath, utf8Json);
			File.Move(tempPath, path, overwrite: true);
		} catch (Exception ex) {
			Debug.WriteLine(ex);
			throw;
		}
	}
}

public sealed class AppSettingsModel {
	/// <summary>
	/// 是否允许多开。默认单实例：再次从资源管理器打开文件时通过命名管道交给已运行的窗口（毫秒级，无需冷启动进程）。
	/// </summary>
	public bool AllowMultipleInstances { get; set; }

	public AppLanguage AppLanguage { get; set; } = AppLanguage.System;

	public AppTheme AppTheme { get; set; } = AppTheme.System;

	/// <summary>启动时恢复上次打开的标签页（未选中的标签页在切换到它时才真正加载）。</summary>
	public bool RestoreLastSession { get; set; } = true;

	public bool ConfirmOnClosingApplication { get; set; } = true;

	public bool ConfirmOnClosingSingleTab { get; set; } = true;

	public bool ConfirmOnClosingOtherTabs { get; set; } = true;

	public bool ConfirmOnClosingAllTabs { get; set; } = true;

	public bool ConfirmOnCancelLoading { get; set; } = true;

	public WindowPlacementModel? WindowPlacement { get; set; }

	public AppSettingsModel Clone() {
		return new AppSettingsModel {
			AllowMultipleInstances = AllowMultipleInstances,
			AppLanguage = AppLanguage,
			AppTheme = AppTheme,
			RestoreLastSession = RestoreLastSession,
			ConfirmOnClosingApplication = ConfirmOnClosingApplication,
			ConfirmOnClosingSingleTab = ConfirmOnClosingSingleTab,
			ConfirmOnClosingOtherTabs = ConfirmOnClosingOtherTabs,
			ConfirmOnClosingAllTabs = ConfirmOnClosingAllTabs,
			ConfirmOnCancelLoading = ConfirmOnCancelLoading,
			WindowPlacement = WindowPlacement?.Clone(),
		};
	}

	public void CopyTo(AppSettingsModel target) {
		target.AllowMultipleInstances = AllowMultipleInstances;
		target.AppLanguage = AppLanguage;
		target.AppTheme = AppTheme;
		target.RestoreLastSession = RestoreLastSession;
		target.ConfirmOnClosingApplication = ConfirmOnClosingApplication;
		target.ConfirmOnClosingSingleTab = ConfirmOnClosingSingleTab;
		target.ConfirmOnClosingOtherTabs = ConfirmOnClosingOtherTabs;
		target.ConfirmOnClosingAllTabs = ConfirmOnClosingAllTabs;
		target.ConfirmOnCancelLoading = ConfirmOnCancelLoading;
	}
}

public sealed class WindowPlacementModel {
	public double Left { get; set; }
	public double Top { get; set; }
	public double Width { get; set; }
	public double Height { get; set; }
	public bool IsMaximized { get; set; }

	public WindowPlacementModel Clone() {
		return new WindowPlacementModel {
			Left = Left,
			Top = Top,
			Width = Width,
			Height = Height,
			IsMaximized = IsMaximized,
		};
	}
}
