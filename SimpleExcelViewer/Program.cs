using SimpleExcelViewer.Models;
using SimpleExcelViewer.Services;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace SimpleExcelViewer;

public static class Program {
	internal static readonly Stopwatch StartupStopwatch = Stopwatch.StartNew();
	internal static string[] InitialArgs { get; private set; } = [];
	internal static bool HasInitialFileArgs { get; private set; }

	[STAThread]
	public static void Main(string[] args) {
		InitialArgs = args;
		HasInitialFileArgs = args.Length > 0;

		Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
		Directory.SetCurrentDirectory(AppContext.BaseDirectory);

		// 1. 编译期源生成 System.Text.Json 零反射读取极简配置（亚毫秒级）
		AppSettingsService.Instance.LoadSettings();

		// 2. 单实例快速通道：若已有窗口在运行，无需初始化 WPF Application 与任何 XAML 资源，直接管道转交路径并退出
		if (!AppSettingsService.Instance.Model.AllowMultipleInstances && !App.TryAcquireSingleInstance(args)) {
			return;
		}

		// 3. 在创建 WPF Application 与解析主题 XAML 之前，第 1 时间在线程池并发启动表格文件头部 512 KB 预读
		if (HasInitialFileArgs) {
			TableBookPrefetcher.Start(args, AppConfig.ValidExtensionsSet);
		}

		App app = new();
		app.InitializeComponent();
		_ = app.Run();
	}
}
