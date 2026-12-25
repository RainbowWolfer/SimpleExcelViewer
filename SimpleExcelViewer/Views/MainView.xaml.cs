using DevExpress.Mvvm;
using RW.Base.WPF.Events;
using RW.Base.WPF.Extensions;
using RW.Base.WPF.Interfaces;
using RW.Base.WPF.ViewModelServices;
using RW.Common.Helpers;
using RW.Common.WPF.Helpers;
using SimpleExcelViewer.Enums;
using SimpleExcelViewer.Events;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.Models;
using SimpleExcelViewer.Services;
using SimpleExcelViewer.Utilities;
using SimpleExcelViewer.ViewModels;
using SimpleExcelViewer.ViewModelServices;
using SimpleExcelViewer.Views.Dialogs;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace SimpleExcelViewer.Views;

public partial class MainView : UserControl {
	public MainView() {
		InitializeComponent();
	}

	private void MainView_DragEnter(object sender, DragEventArgs e) {
		if (e.Data.GetDataPresent(DataFormats.FileDrop)) {
			DropOverlay.Visibility = Visibility.Visible;
		}
	}

	private void MainView_DragLeave(object sender, DragEventArgs e) {
		// DragLeave 在进入子元素时也会触发，只在指针真正离开本控件时隐藏
		Point p = e.GetPosition(this);
		if (p.X <= 0 || p.Y <= 0 || p.X >= ActualWidth || p.Y >= ActualHeight) {
			DropOverlay.Visibility = Visibility.Collapsed;
		}
	}

	private void MainView_DropVisualReset(object sender, DragEventArgs e) {
		DropOverlay.Visibility = Visibility.Collapsed;
	}

	private void StatusFormatButton_Click(object sender, RoutedEventArgs e) {
		if (DataContext is MainViewModel vm) {
			vm.SelectedItem?.RaiseOpenAsRequested(sender as UIElement);
		}
	}

	public static void RevealFileInExplorer(string path) => MainViewModel.RevealFileInExplorer(path);
}

internal class MainViewModel(
	IAppManager appManager,
	IRecentFilesService recentFilesService,
	IRegexConfigService regexConfigService,
	IEventAggregator eventAggregator,
	IApplication application,
	IAppSettingsService appSettingsService,
	IAppStatusService appStatusService,
	ISessionService sessionService
) : ViewModelBase {
	private IOpenFileDialogService OpenFileDialogService => GetService<IOpenFileDialogService>();
	private IMessageBoxServiceEx MessageBoxService => GetService<IMessageBoxServiceEx>();

	private IDialogServiceEx AppSettingsDialogService => GetService<IDialogServiceEx>(nameof(AppSettingsDialogService));
	private IDialogServiceEx FileInfoDialogService => GetService<IDialogServiceEx>(nameof(FileInfoDialogService));
	private IDialogServiceEx AboutDialogService => GetService<IDialogServiceEx>(nameof(AboutDialogService));
	private IDialogServiceEx SourceCodeDialogService => GetService<IDialogServiceEx>(nameof(SourceCodeDialogService));
	private IDialogServiceEx LibrariesDialogService => GetService<IDialogServiceEx>(nameof(LibrariesDialogService));
	private IDialogServiceEx ConfigHighlightDialogService => GetService<IDialogServiceEx>(nameof(ConfigHighlightDialogService));

	public IAppManager AppManager { get; } = appManager;
	public IRecentFilesService RecentFilesService { get; } = recentFilesService;

	public ObservableCollection<TabItemViewModel> TabItems { get; } = [];

	public TabItemViewModel? SelectedItem {
		get => GetProperty(() => SelectedItem);
		set => SetProperty(() => SelectedItem, value);
	}

	public AppMemoryCounter AppMemoryCounter { get; } = new();

	public bool IsLanguageSystem => appSettingsService.Model.AppLanguage == AppLanguage.System;
	public bool IsLanguageEnglish => appSettingsService.Model.AppLanguage == AppLanguage.English;
	public bool IsLanguageChinese => appSettingsService.Model.AppLanguage == AppLanguage.ChineseSimplified;

	public bool IsThemeSystem => appSettingsService.Model.AppTheme == AppTheme.System;
	public bool IsThemeLight => appSettingsService.Model.AppTheme == AppTheme.Light;
	public bool IsThemeDark => appSettingsService.Model.AppTheme == AppTheme.Dark;

	private bool _sessionSaved;

	protected override void OnInitializeInRuntime() {
		base.OnInitializeInRuntime();
		eventAggregator.GetEvent<MainWindowPreviewKeyDownEvent>().Subscribe(OnMainWindowPreviewKeyDown);
		eventAggregator.GetEvent<AppClosingEvent>().Subscribe(_ => SaveSession());
		App.FilesRequested += OnFilesRequestedFromOtherInstance;
	}

	private void OnFilesRequestedFromOtherInstance(IReadOnlyList<string> paths) {
		foreach (string path in paths) {
			HandleFilePath(path.Trim('"'));
		}
		Window? window = Application.Current?.MainWindow;
		if (window is not null) {
			if (window.WindowState == WindowState.Minimized) {
				window.WindowState = WindowState.Normal;
			}
			window.Activate();
		}
	}

	private DelegateCommand? loadedCommand;
	public IDelegateCommand LoadedCommand => loadedCommand ??= new(Loaded);
	private void Loaded() {
		try {
			if (appSettingsService.Model.RestoreLastSession) {
				RestoreSession();
			}
			foreach (string filePath in Environment.GetCommandLineArgs().Skip(1)) {
				HandleFilePath(filePath);
			}
			TableBookPrefetcher.DisposeUnclaimed();
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(MainViewModel));
			MessageBoxService.ShowError(L.Get("Error_OpenFileFailed"), ex);
		}
	}

	private void RestoreSession() {
		SessionModel? session = sessionService.Load();
		if (session is null || session.Tabs.Count == 0) {
			return;
		}
		foreach (TabSessionState state in session.Tabs) {
			if (string.IsNullOrWhiteSpace(state.FilePath) || !File.Exists(state.FilePath)) {
				continue;
			}
			if (TabItems.Any(x => string.Equals(x.FilePath, state.FilePath, StringComparison.OrdinalIgnoreCase))) {
				continue;
			}
			TabItems.Add(new TabItemViewModel(this, regexConfigService, state.FilePath, state));
		}
		if (TabItems.Count > 0) {
			SelectedItem = TabItems[Math.Clamp(session.SelectedIndex, 0, TabItems.Count - 1)];
		}
	}

	private void SaveSession() {
		if (_sessionSaved) {
			return;
		}
		_sessionSaved = true;
		SessionModel session = new() {
			Tabs = [.. TabItems.Select(t => t.CaptureSessionState())],
			SelectedIndex = SelectedItem is null ? 0 : Math.Max(0, TabItems.IndexOf(SelectedItem)),
		};
		sessionService.Save(session);
	}

	private static bool IsFocusWithinInputControl() {
		DependencyObject? source = Keyboard.FocusedElement as DependencyObject;
		for (DependencyObject? current = source; current is not null; current = ViewHelper.GetParent(current)) {
			if (current is TextBoxBase or ComboBox or PasswordBox) {
				return true;
			}
		}
		return false;
	}

	private void OnMainWindowPreviewKeyDown(KeyEventArgs args) {
		bool ctrl = KeyboardHelper.ControlPressed;
		bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
		TabItemViewModel? tab = SelectedItem;

		if (ctrl) {
			switch (args.Key) {
				case Key.O:
					Open();
					args.Handled = true;
					break;
				case Key.F when tab is not null:
					if (shift) {
						tab.OpenFilter();
					} else {
						tab.OpenSearch();
					}
					args.Handled = true;
					break;
				case Key.G when tab is not null:
					tab.OpenGoTo();
					args.Handled = true;
					break;
				case Key.W when tab is not null:
					Close(tab);
					args.Handled = true;
					break;
				case Key.R when tab is not null && CanReload(tab):
					_ = Reload(tab);
					args.Handled = true;
					break;
				case Key.S when shift && tab is not null:
					ExportActive();
					args.Handled = true;
					break;
				case Key.Tab when TabItems.Count > 1 && tab is not null:
					int idx = TabItems.IndexOf(tab);
					SelectedItem = TabItems[(idx + (shift ? -1 : 1) + TabItems.Count) % TabItems.Count];
					args.Handled = true;
					break;
				case Key.V when !IsFocusWithinInputControl():
					OpenPastedFilePath();
					break;
			}
			return;
		}

		if (tab is null) {
			return;
		}
		switch (args.Key) {
			case Key.F3:
				if (!tab.IsSearchOpen) {
					tab.OpenSearch();
				} else if (shift) {
					tab.FindPrevious();
				} else {
					tab.FindNext();
				}
				args.Handled = true;
				break;
			case Key.F2 when !IsFocusWithinInputControl():
				tab.IsDetailOpen = !tab.IsDetailOpen;
				args.Handled = true;
				break;
			case Key.F5 when CanReload(tab):
				_ = Reload(tab);
				args.Handled = true;
				break;
		}
	}

	private DelegateCommand<DragEventArgs>? dropCommand;
	public IDelegateCommand DropCommand => dropCommand ??= new(Drop);
	private void Drop(DragEventArgs args) {
		try {
			if (args.Data is not DataObject dataObject || !dataObject.ContainsFileDropList()) {
				return;
			}
			StringCollection filePaths = dataObject.GetFileDropList();
			foreach (string? filePath in filePaths) {
				HandleFilePath(filePath);
			}
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(MainViewModel));
			MessageBoxService.ShowError(L.Get("Error_OpenFileFailed"), ex);
		}
	}

	private DelegateCommand? openCommand;
	public IDelegateCommand OpenCommand => openCommand ??= new(Open);
	private void Open() {
		try {
			OpenFileDialogService.Filter = AppConfig.GetFileFilterString();
			OpenFileDialogService.Multiselect = true;
			if (OpenFileDialogService.ShowDialog()) {
				foreach (IFileInfo? fileInfo in OpenFileDialogService.Files) {
					HandleFilePath(fileInfo.GetFullName());
				}
			}
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(MainViewModel));
			MessageBoxService.ShowError(L.Get("Error_OpenFileFailed"), ex);
		}
	}

	private DelegateCommand<RecentFileItemModel>? openFileCommand;
	public IDelegateCommand OpenFileCommand => openFileCommand ??= new(OpenFile, CanOpenFile);
	private void OpenFile(RecentFileItemModel item) {
		try {
			if (CanOpenFile(item)) {
				string filePath = item.FilePath;
				if (!File.Exists(filePath)) {
					if (MessageBoxService.ShowOkCancelQuestion(L.Format("Confirm_RemoveMissingRecent", filePath))) {
						RecentFilesService.Remove(filePath);
					}
					return;
				}
				HandleFilePath(filePath);
			}
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(MainViewModel));
			MessageBoxService.ShowError(L.Get("Error_OpenFileFailed"), ex);
		}
	}
	private bool CanOpenFile(RecentFileItemModel? item) => item != null && item.FilePath.IsNotBlank();

	private DelegateCommand? openPastedFilePathCommand;
	public IDelegateCommand OpenPastedFilePathCommand => openPastedFilePathCommand ??= new(OpenPastedFilePath);
	private void OpenPastedFilePath() {
		try {
			if (Clipboard.ContainsFileDropList()) {
				foreach (string? filePath in Clipboard.GetFileDropList()) {
					HandleFilePath(filePath);
				}
				return;
			}
			string text = Clipboard.GetText().Trim().Trim('"');
			if (text.IsNotBlank()) {
				HandleFilePath(text);
			}
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(MainViewModel));
			MessageBoxService.ShowError(L.Get("Error_OpenFileFailed"), ex);
		}
	}

	public void HandleFilePath(string? filePath) {
		if (filePath.IsBlank()) {
			return;
		}
		string fullPath;
		try {
			fullPath = Path.GetFullPath(filePath);
		} catch {
			return;
		}
		if (!File.Exists(fullPath) || !AppConfig.ValidExtensionsSet.Contains(Path.GetExtension(fullPath))) {
			return;
		}

		TabItemViewModel? existing = TabItems.FirstOrDefault(x => string.Equals(x.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));
		if (existing is not null) {
			SelectedItem = existing;
			RecentFilesService.Update(fullPath);
			return;
		}

		TabItemViewModel item = new(this, regexConfigService, fullPath);
		TabItems.Add(item);
		SelectedItem = item;
		RecentFilesService.Update(fullPath);
	}

	public void CloseItem(TabItemViewModel item) {
		item.Dispose();
		TabItems.Remove(item);
	}

	private DelegateCommand<TabItemViewModel>? closeCommand;
	public IDelegateCommand CloseCommand => closeCommand ??= new(Close, CanClose);
	private void Close(TabItemViewModel? item) {
		if (item is not null && CanClose(item)) {
			if (appSettingsService.Model.ConfirmOnClosingSingleTab
				&& !MessageBoxService.ShowOkCancelQuestion(L.Format("Confirm_CloseTab", item.FileName))
			) {
				return;
			}
			CloseItem(item);
		}
	}
	private bool CanClose(TabItemViewModel? item) => item != null;

	private DelegateCommand<TabItemViewModel>? closeOthersCommand;
	public IDelegateCommand CloseOthersCommand => closeOthersCommand ??= new(CloseOthers, CanCloseOthers);
	private void CloseOthers(TabItemViewModel? item) {
		if (item is not null && CanCloseOthers(item)) {
			if (appSettingsService.Model.ConfirmOnClosingOtherTabs
				&& !MessageBoxService.ShowOkCancelQuestion(L.Format("Confirm_CloseOthers", item.FileName))
			) {
				return;
			}
			foreach (TabItemViewModel other in TabItems.Where(x => x != item).ToArray()) {
				CloseItem(other);
			}
		}
	}
	private bool CanCloseOthers(TabItemViewModel? item) => item != null && TabItems.Count > 1;

	private DelegateCommand<TabItemViewModel>? closeAllCommand;
	public IDelegateCommand CloseAllCommand => closeAllCommand ??= new(CloseAll, CanCloseAll);
	private void CloseAll(TabItemViewModel? item) {
		if (CanCloseAll(item)) {
			if (appSettingsService.Model.ConfirmOnClosingAllTabs
				&& !MessageBoxService.ShowOkCancelQuestion(L.Get("Confirm_CloseAll"))
			) {
				return;
			}
			foreach (TabItemViewModel tab in TabItems.ToArray()) {
				CloseItem(tab);
			}
		}
	}
	private bool CanCloseAll(TabItemViewModel? item) => TabItems.IsNotEmpty();

	private DelegateCommand<TabItemViewModel>? copyFilePathCommand;
	public IDelegateCommand CopyFilePathCommand => copyFilePathCommand ??= new(item => item?.FilePath.CopyToClipboard(), item => item != null);

	private DelegateCommand<TabItemViewModel>? copyFileNameCommand;
	public IDelegateCommand CopyFileNameCommand => copyFileNameCommand ??= new(item => item?.FileName.CopyToClipboard(), item => item != null);

	private DelegateCommand<TabItemViewModel>? openInFileExplorerCommand;
	public IDelegateCommand OpenInFileExplorerCommand => openInFileExplorerCommand ??= new(item => {
		if (item is not null) {
			RevealFileInExplorer(item.FilePath);
		}
	}, item => item != null);

	public static void RevealFileInExplorer(string path) {
		if (path.IsBlank()) {
			return;
		}
		try {
			string fullPath = Path.GetFullPath(path);
			ProcessStartInfo psi = File.Exists(fullPath)
				? new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"/select,\"{fullPath}\"", UseShellExecute = false }
				: new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{Path.GetDirectoryName(fullPath)}\"", UseShellExecute = false };
			using Process? _ = Process.Start(psi);
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(MainViewModel));
		}
	}

	private DelegateCommand<TabItemViewModel>? viewFileInfoCommand;
	public IDelegateCommand ViewFileInfoCommand => viewFileInfoCommand ??= new(item => {
		if (item is not null) {
			item.FileInfo.Refresh();
			FileInfoDialogService.ShowDialog(this, new FileInfoDialogParameter(item.FileInfo));
		}
	}, item => item != null);

	private AsyncCommand<TabItemViewModel>? reloadCommand;
	public IDelegateCommand ReloadCommand => reloadCommand ??= new(Reload, CanReload);
	private async Task Reload(TabItemViewModel? item) {
		if (item is not null && CanReload(item)) {
			await item.LoadAsync();
		}
	}
	private bool CanReload(TabItemViewModel? item) => item != null && !item.IsLoading;

	private DelegateCommand? findInActiveTabCommand;
	public IDelegateCommand FindInActiveTabCommand => findInActiveTabCommand ??= new(() => SelectedItem?.OpenSearch(), () => SelectedItem?.TableModel != null);

	private DelegateCommand? filterInActiveTabCommand;
	public IDelegateCommand FilterInActiveTabCommand => filterInActiveTabCommand ??= new(() => SelectedItem?.OpenFilter(), () => SelectedItem?.TableModel != null);

	private DelegateCommand? goToInActiveTabCommand;
	public IDelegateCommand GoToInActiveTabCommand => goToInActiveTabCommand ??= new(() => SelectedItem?.OpenGoTo(), () => SelectedItem?.TableModel != null);

	private DelegateCommand? toggleDetailInActiveTabCommand;
	public IDelegateCommand ToggleDetailInActiveTabCommand => toggleDetailInActiveTabCommand ??= new(() => {
		if (SelectedItem is not null) {
			SelectedItem.IsDetailOpen = !SelectedItem.IsDetailOpen;
		}
	}, () => SelectedItem?.TableModel != null);

	private DelegateCommand? exportActiveCommand;
	public IDelegateCommand ExportActiveCommand => exportActiveCommand ??= new(ExportActive, () => SelectedItem?.TableModel != null);
	private void ExportActive() {
		// 导出流程（保存对话框）属于标签页视图，交由其 ViewModel 处理
		SelectedItem?.RaiseExportRequested();
	}

	private DelegateCommand? toggleFullScreenCommand;
	public IDelegateCommand ToggleFullScreenCommand => toggleFullScreenCommand ??= new(() => appStatusService.FullScreen = !appStatusService.FullScreen);

	private DelegateCommand<AppTheme>? setThemeCommand;
	public IDelegateCommand SetThemeCommand => setThemeCommand ??= new(SetTheme);
	private void SetTheme(AppTheme theme) {
		appSettingsService.Model.AppTheme = theme;
		appSettingsService.SaveSettings();
		ThemeManager.Instance.SetTheme(theme);
		RaisePropertiesChanged(nameof(IsThemeSystem), nameof(IsThemeLight), nameof(IsThemeDark));
	}

	private DelegateCommand? quickToggleThemeCommand;
	public IDelegateCommand QuickToggleThemeCommand => quickToggleThemeCommand ??= new(() => {
		SetTheme(ThemeManager.Instance.IsDark ? AppTheme.Light : AppTheme.Dark);
	});

	private DelegateCommand<AppLanguage>? setLanguageCommand;
	public IDelegateCommand SetLanguageCommand => setLanguageCommand ??= new(SetLanguage);
	private void SetLanguage(AppLanguage language) {
		appSettingsService.Model.AppLanguage = language;
		appSettingsService.SaveSettings();
		LocalizationManager.Instance.SetLanguage(language);
		RaisePropertiesChanged(nameof(IsLanguageSystem), nameof(IsLanguageEnglish), nameof(IsLanguageChinese));
	}

	private DelegateCommand<MouseButtonEventArgs>? tabItemMouseDownCommand;
	public IDelegateCommand TabItemMouseDownCommand => tabItemMouseDownCommand ??= new(args => {
		if (args is not null && args.ChangedButton is MouseButton.Middle
			&& args.Source is FrameworkElement { DataContext: TabItemViewModel tab }) {
			Close(tab);
			args.Handled = true;
		}
	});

	private DelegateCommand? clearAllRecentFilesCommand;
	public IDelegateCommand ClearAllRecentFilesCommand => clearAllRecentFilesCommand ??= new(() => {
		if (!RecentFilesService.IsEmpty && MessageBoxService.ShowOkCancelQuestion(L.Get("Confirm_ClearRecent"))) {
			RecentFilesService.ClearAllRecords();
		}
	}, () => !RecentFilesService.IsEmpty);

	private DelegateCommand? openAppSettingsCommand;
	public IDelegateCommand OpenAppSettingsCommand => openAppSettingsCommand ??= new(() => {
		AppSettingsDialogService.ShowOKCancel(this, new AppSettingsDialogParameter());
		RaisePropertiesChanged(
			nameof(IsLanguageSystem),
			nameof(IsLanguageEnglish),
			nameof(IsLanguageChinese),
			nameof(IsThemeSystem),
			nameof(IsThemeLight),
			nameof(IsThemeDark)
		);
	});

	private DelegateCommand? exitCommand;
	public IDelegateCommand ExitCommand => exitCommand ??= new(() => {
		SaveSession();
		application.TotalShutdown();
	});

	private DelegateCommand? configHighlightCommand;
	public IDelegateCommand ConfigHighlightCommand => configHighlightCommand ??= new(() => ConfigHighlightDialogService.ShowOKCancel(this, null));

	private DelegateCommand? openSourceLibrariesCommand;
	public IDelegateCommand OpenSourceLibrariesCommand => openSourceLibrariesCommand ??= new(() => LibrariesDialogService.ShowDialog(this, null));

	private DelegateCommand? sourceCodeCommand;
	public IDelegateCommand SourceCodeCommand => sourceCodeCommand ??= new(() => SourceCodeDialogService.ShowDialog(this, null));

	private DelegateCommand? aboutCommand;
	public IDelegateCommand AboutCommand => aboutCommand ??= new(() => AboutDialogService.ShowDialog(this, new AboutDialogParameter()));
}
