using DevExpress.Mvvm;
using RW.Base.WPF.Events;
using RW.Base.WPF.Interfaces;
using RW.Base.WPF.ViewModelServices;
using SimpleExcelViewer.Controls;
using SimpleExcelViewer.Events;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.Services;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace SimpleExcelViewer.Views;

public partial class MainWindow : WindowBase {
	private const int WM_QUERYENDSESSION = 0x0011;
	private const int GWL_STYLE = -16;
	private const int WS_OVERLAPPEDWINDOW = 0x00CF0000;
	private const uint MONITOR_DEFAULTTONEAREST = 2;
	private const uint SWP_NOOWNERZORDER = 0x0200;
	private const uint SWP_FRAMECHANGED = 0x0020;
	private const uint SWP_NOZORDER = 0x0004;

	private WINDOWPLACEMENT _savedPlacement;
	private int _savedWin32Style;
	private bool _isWin32FullScreen;

	public MainWindow() {
		InitializeComponent();
	}

	protected override void OnSourceInitialized(EventArgs e) {
		base.OnSourceInitialized(e);

		HwndSource source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
		source.AddHook(WndProc);

		if (DataContext is MainWindowViewModel vm) {
			vm.ApplyInitialPlacement(this);
		}
	}

	/// <summary>
	/// Win32 原子全屏：不改 WPF 的 WindowStyle / ResizeMode（避免替换整棵 Window.Template 重建控件），
	/// 直接通过 SetWindowLongPtr + SetWindowPos 覆盖当前显示器完整像素区（含任务栏）。
	/// </summary>
	internal void SetFullScreen(bool fullScreen) {
		IntPtr hwnd = new WindowInteropHelper(this).Handle;
		if (hwnd == IntPtr.Zero || fullScreen == _isWin32FullScreen) {
			return;
		}

		if (fullScreen) {
			_savedPlacement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
			GetWindowPlacement(hwnd, ref _savedPlacement);
			_savedWin32Style = GetWindowLong(hwnd, GWL_STYLE);

			MONITORINFO mi = new() { cbSize = Marshal.SizeOf<MONITORINFO>() };
			IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
			if (!GetMonitorInfo(monitor, ref mi)) {
				return;
			}

			SetWindowLong(hwnd, GWL_STYLE, _savedWin32Style & ~WS_OVERLAPPEDWINDOW);
			SetWindowPos(
				hwnd,
				IntPtr.Zero,
				mi.rcMonitor.Left,
				mi.rcMonitor.Top,
				mi.rcMonitor.Right - mi.rcMonitor.Left,
				mi.rcMonitor.Bottom - mi.rcMonitor.Top,
				SWP_NOOWNERZORDER | SWP_FRAMECHANGED | SWP_NOZORDER
			);
			_isWin32FullScreen = true;
		} else {
			SetWindowLong(hwnd, GWL_STYLE, _savedWin32Style);
			SetWindowPlacement(hwnd, ref _savedPlacement);
			SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | SWP_NOZORDER | SWP_NOOWNERZORDER | SWP_FRAMECHANGED);
			_isWin32FullScreen = false;
		}
	}

	private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) {
		if (msg == WM_QUERYENDSESSION && DataContext is MainWindowViewModel viewModel) {
			viewModel.MarkExternalShutdown();
		}
		return IntPtr.Zero;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct POINT {
		public int X;
		public int Y;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT {
		public int Left;
		public int Top;
		public int Right;
		public int Bottom;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct WINDOWPLACEMENT {
		public int length;
		public int flags;
		public int showCmd;
		public POINT ptMinPosition;
		public POINT ptMaxPosition;
		public RECT rcNormalPosition;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MONITORINFO {
		public int cbSize;
		public RECT rcMonitor;
		public RECT rcWork;
		public uint dwFlags;
	}

	[DllImport("user32.dll")]
	private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

	[DllImport("user32.dll")]
	private static extern bool SetWindowPlacement(IntPtr hWnd, [In] ref WINDOWPLACEMENT lpwndpl);

	[DllImport("user32.dll")]
	private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

	[DllImport("user32.dll")]
	private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

	[DllImport("user32.dll")]
	private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

	[DllImport("user32.dll")]
	private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

	[DllImport("user32.dll", CharSet = CharSet.Auto)]
	private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
}

internal class MainWindowViewModel(
	IEventAggregator eventAggregator,
	IApplication application,
	IAppStatusService appStatusService,
	IAppSettingsService appSettingsService
) : ViewModelBase {
	private ICurrentWindowServiceEx CurrentWindowService => GetService<ICurrentWindowServiceEx>();
	private IMessageBoxServiceEx MessageBoxService => GetService<IMessageBoxServiceEx>();

	private bool _isExternalShutdown;

	public void MarkExternalShutdown() => _isExternalShutdown = true;

	protected override void OnInitializeInRuntime() {
		base.OnInitializeInRuntime();
		appStatusService.OnFullScreenChanged += AppStatusService_OnFullScreenChanged;
	}

	public void ApplyInitialPlacement(Window window) {
		WindowPlacementModel? p = appSettingsService.Model.WindowPlacement;
		if (p is null || p.Width < 300 || p.Height < 200) {
			return;
		}
		// 确保恢复的位置仍在当前虚拟屏幕内（防止拔掉外接显示器后窗口飞出屏幕）
		double vLeft = SystemParameters.VirtualScreenLeft;
		double vTop = SystemParameters.VirtualScreenTop;
		double vRight = vLeft + SystemParameters.VirtualScreenWidth;
		double vBottom = vTop + SystemParameters.VirtualScreenHeight;
		if (p.Left + 100 >= vLeft && p.Left <= vRight - 100 && p.Top + 60 >= vTop && p.Top <= vBottom - 60) {
			window.WindowStartupLocation = WindowStartupLocation.Manual;
			window.Left = p.Left;
			window.Top = p.Top;
		}
		window.Width = Math.Min(p.Width, SystemParameters.VirtualScreenWidth);
		window.Height = Math.Min(p.Height, SystemParameters.VirtualScreenHeight);
		if (p.IsMaximized) {
			window.WindowState = WindowState.Maximized;
		}
	}

	private void SavePlacement(Window window) {
		Rect bounds = window.WindowState == WindowState.Normal ? new Rect(window.Left, window.Top, window.Width, window.Height) : window.RestoreBounds;
		if (bounds.Width >= 300 && bounds.Height >= 200) {
			appSettingsService.Model.WindowPlacement = new WindowPlacementModel {
				Left = bounds.Left,
				Top = bounds.Top,
				Width = bounds.Width,
				Height = bounds.Height,
				IsMaximized = window.WindowState == WindowState.Maximized,
			};
			appSettingsService.SaveSettings();
		}
	}

	private void AppStatusService_OnFullScreenChanged(IAppStatusService sender, EventArgs args) {
		if (CurrentWindowService.GetWindow() is MainWindow mainWindow) {
			mainWindow.SetFullScreen(sender.FullScreen);
		}
	}

	private DelegateCommand<KeyEventArgs>? previewKeyDownCommand;
	public IDelegateCommand PreviewKeyDownCommand => previewKeyDownCommand ??= new(PreviewKeyDown);
	private void PreviewKeyDown(KeyEventArgs args) {
		if (args.Key == Key.F11) {
			args.Handled = true;
			appStatusService.FullScreen = !appStatusService.FullScreen;
			return;
		}
		eventAggregator.GetEvent<MainWindowPreviewKeyDownEvent>().Publish(args);
	}

	private DelegateCommand<EventArgs>? closedCommand;
	public IDelegateCommand ClosedCommand => closedCommand ??= new(_ => application.Shutdown());

	private DelegateCommand<CancelEventArgs>? closingCommand;
	public IDelegateCommand ClosingCommand => closingCommand ??= new(Closing);
	private void Closing(CancelEventArgs args) {
		if (!_isExternalShutdown && appSettingsService.Model.ConfirmOnClosingApplication) {
			if (!MessageBoxService.ShowOkCancelQuestion(L.Get("Confirm_ExitApp"))) {
				args.Cancel = true;
				return;
			}
		}

		if (CurrentWindowService.GetWindow() is MainWindow window) {
			if (appStatusService.FullScreen) {
				window.SetFullScreen(false);
			}
			SavePlacement(window);
		}
		eventAggregator.GetEvent<AppClosingEvent>().Publish(true);
	}
}
