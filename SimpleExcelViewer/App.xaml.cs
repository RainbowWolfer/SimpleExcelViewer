using Autofac;
using RW.Base.WPF;
using RW.Base.WPF.Configs;
using RW.Base.WPF.Extensions;
using RW.Base.WPF.Interfaces;
using RW.Base.WPF.ViewModels;
using RW.Common.WPF.Globalization;
using RW.Common.WPF.Helpers;
using SimpleExcelViewer.Configs;
using SimpleExcelViewer.Enums;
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

	public static IReadOnlyList<string>? Args { get; private set; }

	private static readonly Stopwatch startupStopWatch = new();

	static App() {
		Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
		DebugConfig.Print = o => Debug.WriteLine(o);
		AppArgsService.OnPipeArgsHandled += AppArgsService_OnPipeArgsHandled;
		startupStopWatch.Start();
	}

	private static void AppArgsService_OnPipeArgsHandled(IReadOnlyList<string> args) {
		Args = args;
	}

	private AppSettingsService AppSettingsService { get; }

	protected override bool EnablePipeServerStream => false;

	protected override int PreMainWindowDelayMilliseconds => 0;

	public App() {
		instance = this;
		RenderOptions.ProcessRenderMode = RenderMode.Default;

		AppSettingsService = new AppSettingsService((AppFolderConfig)FolderConfig);
		AppSettingsService.LoadSettings();

		string appDirectory = AppDomain.CurrentDomain.BaseDirectory;
		Directory.SetCurrentDirectory(appDirectory);
	}

	protected override void BeforeLoadingModules() {
		base.BeforeLoadingModules();
#if DEBUG
		StartMcpProbes();
#endif
	}

	protected override void BeforeTotalShutdown() {
#if DEBUG
		StopMcpProbes();
#endif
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

	protected override CultureInfo? GetCultureInfo() {
		return AppSettingsService.Model.AppLanguage switch {
			AppLanguage.English => KnownCultures.EnglishNeutral,
			AppLanguage.Chinese => KnownCultures.ChineseNeutral,
			AppLanguage.Malaysian => new CultureInfo("ms"),
			AppLanguage.Russian => KnownCultures.RussianRussia,
			AppLanguage.Japanese => KnownCultures.JapaneseJapan,
			AppLanguage.Korean => KnownCultures.KoreanKorea,
			AppLanguage.French => KnownCultures.FrenchNeutral,
			AppLanguage.German => KnownCultures.GermanNeutral,
			AppLanguage.Spanish => KnownCultures.SpanishNeutral,
			AppLanguage.Italian => new CultureInfo("it"),
			_ => null,
		};
	}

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