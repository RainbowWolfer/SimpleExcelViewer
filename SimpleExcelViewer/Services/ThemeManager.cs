using FastWpfGrid;
using Microsoft.Win32;
using SimpleExcelViewer.Enums;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace SimpleExcelViewer.Services;

/// <summary>
/// 浅色 / 深色 / 跟随系统主题热切换管理器：
/// 1. 原子替换 Application.Current.Resources.MergedDictionaries 中的主题色板字典；
/// 2. 同步 Windows 11 原生标题栏暗色属性（DWMWA_USE_IMMERSIVE_DARK_MODE）；
/// 3. 为 FastWpfGrid 位图渲染器提供零绑定开销的结构体配色快照，并在系统主题变化时自动跟随。
/// </summary>
public readonly record struct GridPalette(
	Color Background,
	Color AlternateRow,
	Color CellFont,
	Color HeaderBackground,
	Color HeaderCurrentBackground,
	Color GridLine,
	Color Selected,
	Color SelectedText,
	Color MouseOverRow,
	Color SearchActiveBg,
	Color SearchActiveFg,
	Color SearchActiveBorder,
	Color SearchPassiveBg
);

public sealed class ThemeManager : INotifyPropertyChanged {
	public static ThemeManager Instance { get; } = new();

	private static readonly Uri LightUri = new("pack://application:,,,/SimpleExcelViewer;component/Resources/Themes/Light.xaml", UriKind.Absolute);
	private static readonly Uri DarkUri = new("pack://application:,,,/SimpleExcelViewer;component/Resources/Themes/Dark.xaml", UriKind.Absolute);

	public static readonly GridPalette LightGridPalette = new(
		Background: Color.FromRgb(255, 255, 255),
		AlternateRow: Color.FromRgb(249, 250, 251),
		CellFont: Color.FromRgb(17, 24, 39),
		HeaderBackground: Color.FromRgb(242, 244, 247),
		HeaderCurrentBackground: Color.FromRgb(219, 234, 254),
		GridLine: Color.FromRgb(228, 231, 236),
		Selected: Color.FromRgb(37, 99, 235),
		SelectedText: Colors.White,
		MouseOverRow: Color.FromRgb(241, 245, 249),
		SearchActiveBg: Color.FromRgb(254, 240, 138),
		SearchActiveFg: Color.FromRgb(113, 63, 18),
		SearchActiveBorder: Color.FromRgb(217, 119, 6),
		SearchPassiveBg: Color.FromRgb(254, 249, 195)
	);

	public static readonly GridPalette DarkGridPalette = new(
		Background: Color.FromRgb(24, 26, 31),
		AlternateRow: Color.FromRgb(29, 32, 38),
		CellFont: Color.FromRgb(235, 238, 244),
		HeaderBackground: Color.FromRgb(33, 37, 45),
		HeaderCurrentBackground: Color.FromRgb(30, 58, 95),
		GridLine: Color.FromRgb(46, 51, 61),
		Selected: Color.FromRgb(37, 99, 235),
		SelectedText: Colors.White,
		MouseOverRow: Color.FromRgb(36, 41, 50),
		SearchActiveBg: Color.FromRgb(120, 74, 12),
		SearchActiveFg: Color.FromRgb(254, 243, 199),
		SearchActiveBorder: Color.FromRgb(245, 158, 11),
		SearchPassiveBg: Color.FromRgb(66, 50, 18)
	);

	private ResourceDictionary? _activeThemeDict;
	private bool _hookedSystemEvents;

	public AppTheme Theme { get; private set; } = AppTheme.System;
	public bool IsDark { get; private set; }
	public GridPalette GridPalette => IsDark ? DarkGridPalette : LightGridPalette;

	public event PropertyChangedEventHandler? PropertyChanged;
	public event Action? ThemeChanged;

	private ThemeManager() {
	}

	public static bool DetectSystemDark() {
		try {
			using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
			if (key?.GetValue("AppsUseLightTheme") is int useLight) {
				return useLight == 0;
			}
		} catch {
		}
		return false;
	}

	public void SetTheme(AppTheme theme, bool force = false) {
		bool dark = theme switch {
			AppTheme.Dark => true,
			AppTheme.Light => false,
			_ => DetectSystemDark(),
		};

		bool themeChanged = force || theme != Theme || dark != IsDark || _activeThemeDict is null;
		Theme = theme;
		IsDark = dark;
		if (!themeChanged) {
			return;
		}

		Application? app = Application.Current;
		if (app is not null) {
			Collection<ResourceDictionary> dicts = app.Resources.MergedDictionaries;
			string expectedToken = dark ? "/Themes/Dark.xaml" : "/Themes/Light.xaml";

			if (_activeThemeDict is not null) {
				ResourceDictionary next = new() { Source = dark ? DarkUri : LightUri };
				int idx = dicts.IndexOf(_activeThemeDict);
				if (idx >= 0) {
					dicts[idx] = next;
				} else {
					dicts.Insert(0, next);
				}
				_activeThemeDict = next;
			} else {
				// 若 App.xaml 中预置的主题字典恰好与目标一致（如浅色模式），直接复用免去二次解析 BAML
				int existingIdx = -1;
				for (int i = 0; i < dicts.Count; i++) {
					string? src = dicts[i].Source?.OriginalString;
					if (src is not null && src.Contains("/Themes/", StringComparison.OrdinalIgnoreCase)) {
						existingIdx = i;
						break;
					}
				}
				if (existingIdx >= 0) {
					string? existingSrc = dicts[existingIdx].Source?.OriginalString;
					if (!force && existingSrc is not null && existingSrc.Contains(expectedToken, StringComparison.OrdinalIgnoreCase)) {
						_activeThemeDict = dicts[existingIdx];
					} else {
						ResourceDictionary next = new() { Source = dark ? DarkUri : LightUri };
						dicts[existingIdx] = next;
						_activeThemeDict = next;
					}
				} else {
					ResourceDictionary next = new() { Source = dark ? DarkUri : LightUri };
					dicts.Insert(0, next);
					_activeThemeDict = next;
				}
			}

			foreach (Window window in app.Windows) {
				ApplyWindowImmersiveDarkMode(window);
			}
		}

		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Theme)));
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDark)));
		ThemeChanged?.Invoke();
	}

	public static void ApplyGridTheme(FastGridControl grid) {
		GridPalette p = Instance.GridPalette;
		grid.BackgroundColor = p.Background;
		grid.AlternatingColors = [p.Background, p.AlternateRow];
		grid.CellFontColor = p.CellFont;
		grid.HeaderBackground = p.HeaderBackground;
		grid.HeaderCurrentBackground = p.HeaderCurrentBackground;
		grid.GridLineColor = p.GridLine;
		grid.SelectedColor = p.Selected;
		grid.SelectedTextColor = p.SelectedText;
		grid.MouseOverRowColor = p.MouseOverRow;
		grid.InvalidateAll();
	}

	public static void ApplyWindowImmersiveDarkMode(Window window) {
		IntPtr hwnd = new WindowInteropHelper(window).Handle;
		if (hwnd == IntPtr.Zero) {
			return;
		}
		int useDark = Instance.IsDark ? 1 : 0;
		// Windows 11 / 10 20H1+: DWMWA_USE_IMMERSIVE_DARK_MODE = 20（旧版 19）
		_ = DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int));
	}

	internal void EnsureSystemHook() {
		if (_hookedSystemEvents) {
			return;
		}
		_hookedSystemEvents = true;
		SystemEvents.UserPreferenceChanged += (_, e) => {
			if (e.Category == UserPreferenceCategory.General && Theme == AppTheme.System) {
				System.Windows.Threading.Dispatcher? dispatcher = Application.Current?.Dispatcher;
				if (dispatcher is not null) {
					_ = dispatcher.BeginInvoke(() => SetTheme(AppTheme.System));
				}
			}
		};
	}

	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
