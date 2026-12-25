using Autofac;
using RW.Base.WPF;
using RW.Base.WPF.Configs;
using RW.Base.WPF.Extensions;
using RW.Base.WPF.Interfaces;
using RW.Base.WPF.ViewModels;
using RW.Common.WPF.Helpers;
using SimpleExcelViewer.Configs;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.Models;
using SimpleExcelViewer.Services;
using SimpleExcelViewer.Views;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace SimpleExcelViewer;

public partial class App : ApplicationBase {
	private static App? instance;
	public static App Instance => instance!;

	private static readonly Stopwatch startupStopWatch = new();

	/// <summary>单实例模式下，其他进程通过命名管道发来的待打开文件路径。</summary>
	public static event Action<IReadOnlyList<string>>? FilesRequested;

	static App() {
		Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
		DebugConfig.Print = o => Debug.WriteLine(o);
		AppArgsService.OnPipeArgsHandled += args => FilesRequested?.Invoke(args);
		startupStopWatch.Start();
	}

	private AppSettingsService AppSettingsService { get; }

	/// <summary>单实例模式下启用命名管道，接收新进程转发的文件路径（毫秒级切换，免去冷启动）。</summary>
	protected override bool EnablePipeServerStream => !AppSettingsService.Model.AllowMultipleInstances;

	protected override int PreMainWindowDelayMilliseconds => 0;

	public App() {
		instance = this;
		RenderOptions.ProcessRenderMode = RenderMode.Default;

		AppSettingsService = new AppSettingsService((AppFolderConfig)FolderConfig);
		AppSettingsService.LoadSettings();
		LocalizationManager.Instance.SetLanguage(AppSettingsService.Model.AppLanguage);

		string appDirectory = AppDomain.CurrentDomain.BaseDirectory;
		Directory.SetCurrentDirectory(appDirectory);
	}

	protected override void BeforeLoadingModules() {
		base.BeforeLoadingModules();
		ThemeManager.Instance.SetTheme(AppSettingsService.Model.AppTheme);
		// 只有当前进程真正要创建主窗口时才启动预读，与容器初始化并行进行
		TableBookPrefetcher.Start(Environment.GetCommandLineArgs().Skip(1), AppConfig.ValidExtensionsSet);
#if DEBUG
		StartMcpProbes();
#endif
	}

	protected override void BeforeTotalShutdown() {
#if DEBUG
		StopMcpProbes();
#endif
		TableBookPrefetcher.DisposeUnclaimed();
		base.BeforeTotalShutdown();
	}

	protected override void Loaded() {
		base.Loaded();
		startupStopWatch.Stop();
		Debug.WriteLine($"app started in {startupStopWatch.ElapsedMilliseconds} ms");
		((AppManagerEx)AppManager).AppStartupTimeSpan = TimeSpan.FromMilliseconds(startupStopWatch.ElapsedMilliseconds);
	}

	protected override string GetMutexName() {
		if (AppSettingsService.Model.AllowMultipleInstances) {
			return string.Empty;
		}
		return base.GetMutexName();
	}

	protected override CultureInfo? GetCultureInfo() => LocalizationManager.Instance.Culture;

	protected override Window GetMainWindow() => new MainWindow();

	protected override AppManager GetAppManager() => new AppManagerEx();
	protected override DllLoader GetDllLoader() => new _DllLoader();
	protected override IoCInitializer GetIoCInitializer(IApplication application) => new _IoCInitializer(application);
	protected override FolderConfig GetFolderConfig(IAppManager appManager) => new AppFolderConfig(appManager);

	protected override void ShowFatalDialog(Exception exception) {
		exception.ToString().CopyToClipboard();
		MessageBox.Show(exception.ToString(), "Fatal Error");
	}

	private class _DllLoader : DllLoader {
		protected override IEnumerable<Assembly> LoadAssemblies() {
			yield return typeof(App).Assembly;
		}

		protected override bool MatchAssembly(AssemblyFileInfo fileInfo) {
			return fileInfo.FileName.StartsWith("SimpleExcelViewer", StringComparison.OrdinalIgnoreCase);
		}
	}

	private class _IoCInitializer(IApplication application) : IoCInitializer(application) {
		private readonly App application = (App)application;

		protected override void InitializeDependencies() {
			base.InitializeDependencies();
			builder.RegisterInstance(application.AppSettingsService).As<IAppSettingsService>();
		}
	}
}
