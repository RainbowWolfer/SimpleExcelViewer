using RW.Common.WPF.Helpers;
using RW.Common.WPF.Utilities;
using SimpleExcelViewer.Configs;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.Models;
using SimpleExcelViewer.Services;
using SimpleExcelViewer.Utilities;
using SimpleExcelViewer.Views;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace SimpleExcelViewer;

public partial class App : Application {
	private const string ArgSeparator = "|";
	private const string SingleInstanceKey = "RainbowWolfer." + AppConfig.AppName;

	private static Mutex? singleInstanceMutex;
	private static App? instance;
	public static App Instance => instance!;

	private CancellationTokenSource? pipeServerCts;
	private bool isShuttingDown;

	/// <summary>单实例模式下，其他进程通过命名管道发来的待打开文件路径。</summary>
	public static event Action<IReadOnlyList<string>>? FilesRequested;

	internal static bool TryAcquireSingleInstance(string[] args) {
		singleInstanceMutex = new Mutex(true, SingleInstanceKey, out bool createdNew);
		if (createdNew) {
			return true;
		}

		try {
			singleInstanceMutex.Dispose();
			singleInstanceMutex = null;
		} catch {
		}

		try {
			WindowActivator.ActivateOtherInstanceWindow(Process.GetCurrentProcess().ProcessName);
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		}

		if (args.Length > 0) {
			try {
				using NamedPipeClientStream client = new(serverName: ".", pipeName: SingleInstanceKey, direction: PipeDirection.Out);
				client.Connect(2000);
				using StreamWriter writer = new(client) { AutoFlush = true };
				string payload = string.Join(ArgSeparator, args);
				if (!string.IsNullOrWhiteSpace(payload)) {
					writer.WriteLine(payload);
				}
			} catch (Exception ex) {
				Debug.WriteLine(ex);
			}
		}

		return false;
	}

	public App() {
		instance = this;
		RenderOptions.ProcessRenderMode = RenderMode.Default;

		if (AppConfig.IsRelease) {
			DispatcherUnhandledException += OnDispatcherUnhandledException;
			AppDomain.CurrentDomain.UnhandledException += OnCurrentDomainUnhandledException;
			TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
		}

		LocalizationManager.Instance.SetLanguage(AppSettingsService.Instance.Model.AppLanguage);
		CultureInfo culture = LocalizationManager.Instance.Culture;
		CultureInfo.CurrentUICulture = culture;
		CultureInfo.CurrentCulture = culture;
	}

	protected override void OnStartup(StartupEventArgs e) {
		base.OnStartup(e);

		ThemeManager.Instance.SetTheme(AppSettingsService.Instance.Model.AppTheme);

		MainWindow mainWindow = new();
		MainWindow = mainWindow;
		mainWindow.Show();

		Program.StartupStopwatch.Stop();
		AppManagerEx.Instance.AppStartupTimeSpan = Program.StartupStopwatch.Elapsed;
		Debug.WriteLine($"app started in {Program.StartupStopwatch.ElapsedMilliseconds} ms");

#if DEBUG
		StartMcpProbes();
#endif

		if (!AppSettingsService.Instance.Model.AllowMultipleInstances) {
			StartPipeServer();
		}

		// 将非关键系统监听与最近文件后台初始化延后到首屏空闲帧，绝不阻塞首屏绘制与后台多核解析
		_ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, static () => {
			ThemeManager.Instance.EnsureSystemHook();
			RecentFilesService.Instance.EnsureInitialized();
		});
	}

	public void TotalShutdown() {
		if (isShuttingDown) {
			return;
		}
		isShuttingDown = true;

#if DEBUG
		StopMcpProbes();
#endif
		TableBookPrefetcher.DisposeUnclaimed();

		try {
			pipeServerCts?.Cancel();
			pipeServerCts?.Dispose();
			pipeServerCts = null;
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		}

		RecentFilesService.Instance.Shutdown();

		try {
			singleInstanceMutex?.ReleaseMutex();
			singleInstanceMutex?.Dispose();
			singleInstanceMutex = null;
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		}

		foreach (Window window in Windows.OfType<Window>().ToArray()) {
			try {
				window.Close();
			} catch (Exception ex) {
				Debug.WriteLine(ex);
			}
		}

		Shutdown();
	}

	private void StartPipeServer() {
		CancellationTokenSource cts = new();
		pipeServerCts = cts;
		_ = Task.Run(() => PipeServerLoopAsync(cts.Token));
	}

	private async Task PipeServerLoopAsync(CancellationToken cancellationToken) {
		int consecutiveErrors = 0;
		while (!isShuttingDown && !cancellationToken.IsCancellationRequested) {
			NamedPipeServerStream? server = null;
			try {
				server = new NamedPipeServerStream(
					pipeName: SingleInstanceKey,
					direction: PipeDirection.In,
					maxNumberOfServerInstances: NamedPipeServerStream.MaxAllowedServerInstances,
					transmissionMode: PipeTransmissionMode.Byte,
					options: PipeOptions.Asynchronous
				);
				consecutiveErrors = 0;

				await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
				using StreamReader reader = new(server);
				string? argsLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
				if (!string.IsNullOrWhiteSpace(argsLine)) {
					string[] paths = argsLine.Split(ArgSeparator, StringSplitOptions.RemoveEmptyEntries);
					if (paths.Length > 0) {
						_ = Dispatcher.BeginInvoke(() => FilesRequested?.Invoke(paths));
					}
				}
			} catch (OperationCanceledException) {
				break;
			} catch (Exception ex) {
				Debug.WriteLine(ex);
				consecutiveErrors++;
				if (consecutiveErrors > 5) {
					break;
				}
				try {
					await Task.Delay(150, cancellationToken).ConfigureAwait(false);
				} catch (OperationCanceledException) {
					break;
				}
			} finally {
				server?.Dispose();
			}
		}
	}

	private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e) {
		e.Handled = true;
		HandleFatalException(e.Exception);
	}

	private void OnCurrentDomainUnhandledException(object sender, UnhandledExceptionEventArgs e) {
		if (e.ExceptionObject is Exception exception) {
			HandleFatalException(exception);
		}
	}

	private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e) {
		e.SetObserved();
		DebugLog.LogHandledException(e.Exception, "UnobservedTaskException");
	}

	private void HandleFatalException(Exception exception) {
		DebugLog.LogFatalException(exception);
		try {
			exception.ToString().CopyToClipboard();
		} catch {
		}
		MessageBox.Show(exception.ToString(), "Fatal Error");
		TotalShutdown();
	}
}
