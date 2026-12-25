using SimpleExcelViewer.Services;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace SimpleExcelViewer.Controls;

public class WindowBase : Window {
	private const int WmSetIcon = 0x0080;
	private const int IconSmall = 0;
	private const int IconBig = 1;
	private const uint ImageIcon = 1;
	private const uint LrShared = 0x00008000;
	private const int SmCxIcon = 11;
	private const int SmCyIcon = 12;
	private const int SmCxSmIcon = 49;
	private const int SmCySmIcon = 50;
	private static readonly IntPtr IdiApplication = new(32512);
	private static readonly IntPtr FirstIconResourceId = new(1);

	public WindowBase() {
		SetResourceReference(BackgroundProperty, "Brush.Surface");
		SetResourceReference(ForegroundProperty, "Brush.Text.Primary");
	}

	protected override void OnSourceInitialized(EventArgs e) {
		base.OnSourceInitialized(e);
		ThemeManager.ApplyWindowImmersiveDarkMode(this);
		ApplyDpiMatchedNativeIcon();
	}

	protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) {
		base.OnDpiChanged(oldDpi, newDpi);
		ApplyDpiMatchedNativeIcon();
	}

	private void ApplyDpiMatchedNativeIcon() {
		if (Icon is not null) {
			return;
		}

		IntPtr hwnd = new WindowInteropHelper(this).Handle;
		if (hwnd == IntPtr.Zero) {
			return;
		}

		IntPtr hModule = GetModuleHandleW(null);
		if (hModule == IntPtr.Zero) {
			return;
		}

		DpiScale dpiScale = VisualTreeHelper.GetDpi(this);
		uint dpi = (uint)Math.Max(96, Math.Round(96.0 * dpiScale.DpiScaleX));

		int smallW = GetSystemMetricsForDpi(SmCxSmIcon, dpi);
		int smallH = GetSystemMetricsForDpi(SmCySmIcon, dpi);
		int bigW = GetSystemMetricsForDpi(SmCxIcon, dpi);
		int bigH = GetSystemMetricsForDpi(SmCyIcon, dpi);

		IntPtr hSmallIcon = LoadNativeIconFrame(hModule, smallW, smallH);
		if (hSmallIcon != IntPtr.Zero) {
			_ = SendMessageW(hwnd, WmSetIcon, new IntPtr(IconSmall), hSmallIcon);
		}

		IntPtr hBigIcon = LoadNativeIconFrame(hModule, bigW, bigH);
		if (hBigIcon != IntPtr.Zero) {
			_ = SendMessageW(hwnd, WmSetIcon, new IntPtr(IconBig), hBigIcon);
		}
	}

	private static IntPtr LoadNativeIconFrame(IntPtr hModule, int width, int height) {
		IntPtr hIcon = LoadImageW(hModule, IdiApplication, ImageIcon, width, height, LrShared);
		if (hIcon == IntPtr.Zero) {
			hIcon = LoadImageW(hModule, FirstIconResourceId, ImageIcon, width, height, LrShared);
		}
		return hIcon;
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern IntPtr GetModuleHandleW(string? lpModuleName);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern IntPtr LoadImageW(IntPtr hInst, IntPtr name, uint type, int cx, int cy, uint fuLoad);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern IntPtr SendMessageW(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
