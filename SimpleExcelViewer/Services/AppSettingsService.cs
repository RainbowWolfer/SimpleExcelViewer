using Newtonsoft.Json;
using RW.Base.WPF.DependencyInjections;
using RW.Base.WPF.Services;
using SimpleExcelViewer.Configs;
using SimpleExcelViewer.Enums;

namespace SimpleExcelViewer.Services;

public interface IAppSettingsService : ISettingsServiceBase<AppSettingsModel> {

}

internal class AppSettingsService(
	AppFolderConfig appFolderConfig
) : JsonSettingsServiceBase<AppSettingsModel>, ISingletonDependency, IAppSettingsService {
	public override string FilePath => appFolderConfig.AppSettingsFilePath;
	public override AppSettingsModel GetDefaultModel() => new();
}

/// <summary> map to self </summary>
[JsonObject]
public class AppSettingsModel {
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
}

public sealed class WindowPlacementModel {
	public double Left { get; set; }
	public double Top { get; set; }
	public double Width { get; set; }
	public double Height { get; set; }
	public bool IsMaximized { get; set; }
}
