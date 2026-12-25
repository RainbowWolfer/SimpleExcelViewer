using DevExpress.Mvvm;
using RW.Common.Models;
using RW.Common.WPF.Helpers;
using System.Diagnostics;
using System.Reflection;

namespace SimpleExcelViewer.Configs;

public sealed class AppManagerEx : BindableBase {
	public static AppManagerEx Instance { get; } = new();

	private string? appFullVersion;

	public string Author => "RainbowWolfer";
	public string AppName => AppConfig.AppName;
	public string BuildMode => AppConfig.IsRelease ? "Release" : "Debug";
	public bool IsRelease => AppConfig.IsRelease;

	/// <summary>仅在打开“关于”弹窗时按需读取 PE 版本资源与 UAC 令牌，避免冷启动首屏磁盘与令牌查询开销。</summary>
	public string AppFullVersion => appFullVersion ??= BuildAppFullVersion();

	public TimeSpan AppStartupTimeSpan {
		get => GetProperty(() => AppStartupTimeSpan);
		set => SetProperty(() => AppStartupTimeSpan, value);
	}

	private AppManagerEx() {
	}

	private string BuildAppFullVersion() {
		string versionText;
		try {
			string? exePath = Environment.ProcessPath;
			if (!string.IsNullOrWhiteSpace(exePath)) {
				FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(exePath);
				versionText = VersionStruct.FromFileVersionInfo(fvi).FullVersion;
			} else {
				Version ver = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 2, 0, 0);
				versionText = ver.ToString();
			}
		} catch (Exception ex) {
			Debug.WriteLine(ex);
			versionText = "0.2.0";
		}

		List<string> parts = [versionText, BuildMode];
		switch (SystemHelper.TryGetIsAdministrator) {
			case null:
				parts.Add("UAC Unknown");
				break;
			case true:
				parts.Add("Administrator");
				break;
			case false:
				break;
		}
		return string.Join(" - ", parts);
	}
}
