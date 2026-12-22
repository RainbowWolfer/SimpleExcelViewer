using DevExpress.Mvvm;
using RW.Base.WPF.Events;
using RW.Base.WPF.Extensions;
using RW.Base.WPF.Interfaces;
using RW.Base.WPF.ViewModelServices;
using RW.Common.Helpers;
using RW.Common.WPF.Helpers;
using SimpleExcelViewer.Events;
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
}

internal class MainViewModel(
	IAppManager appManager,
	IRecentFilesService recentFilesService,
	IRegexConfigService regexConfigService,
	IEventAggregator eventAggregator,
	IApplication application,
	IAppSettingsService appSettingsService
) : ViewModelBase {
	private IOpenFileDialogService OpenFileDialogService => GetService<IOpenFileDialogService>();
	private IMessageBoxServiceEx MessageBoxService => GetService<IMessageBoxServiceEx>();
	private IDispatcherServiceEx DispatcherService => GetService<IDispatcherServiceEx>();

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

	protected override void OnInitializeInRuntime() {
		base.OnInitializeInRuntime();
		eventAggregator.GetEvent<MainWindowPreviewKeyDownEvent>().Subscribe(OnMainWindowPreviewKeyDown);
	}

	private DelegateCommand? loadedCommand;
	public IDelegateCommand LoadedCommand => loadedCommand ??= new(Loaded);
	private void Loaded() {
		try {
			IEnumerable<string> args = Environment.GetCommandLineArgs().Skip(1);
			foreach (string filePath in args) {
				HandleFilePath(filePath);
			}
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(MainViewModel));
			MessageBoxService.ShowError("Opening file failed.", ex);
		}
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
		if (KeyboardHelper.ControlPressed) {
			if (args.Key is Key.O) {
				Open();
				args.Handled = true;
			} else if (args.Key is Key.F) {
				if (SelectedItem is not null) {
					SelectedItem.OpenSearch();
					args.Handled = true;
				}
			} else if (args.Key is Key.W) {
				if (SelectedItem is not null) {
					Close(SelectedItem);
					args.Handled = true;
				}
			} else if (args.Key is Key.R) {
				if (SelectedItem is not null && CanReload(SelectedItem)) {
					_ = Reload(SelectedItem);
					args.Handled = true;
				}
			} else if (args.Key is Key.V && !IsFocusWithinInputControl()) {
				OpenPastedFilePath();
			}
		} else if (args.Key is Key.F3 && SelectedItem is not null) {
			if (!SelectedItem.IsSearchOpen) {
				SelectedItem.OpenSearch();
			} else if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) {
				SelectedItem.FindPrevious();
			} else {
				SelectedItem.FindNext();
			}
			args.Handled = true;
		} else if (args.Key is Key.F5 && SelectedItem is not null && CanReload(SelectedItem)) {
			_ = Reload(SelectedItem);
			args.Handled = true;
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
			MessageBoxService.ShowError("Opening file failed.", ex);
		}
	}

	private DelegateCommand? openCommand;
	public IDelegateCommand OpenCommand => openCommand ??= new(Open);
	private void Open() {
		try {
			OpenFileDialogService.Filter = AppConfig.ValidFileFilterString;
			OpenFileDialogService.Multiselect = true;
			if (OpenFileDialogService.ShowDialog()) {
				foreach (IFileInfo? fileInfo in OpenFileDialogService.Files) {
					string filePath = fileInfo.GetFullName();
					HandleFilePath(filePath);
				}
			}
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(MainViewModel));
			MessageBoxService.ShowError("Opening file failed.", ex);
		}
	}

	private DelegateCommand<RecentFileItemModel>? openFileCommand;
	public IDelegateCommand OpenFileCommand => openFileCommand ??= new(OpenFile, CanOpenFile);
	private void OpenFile(RecentFileItemModel item) {
		try {
			if (CanOpenFile(item)) {
				string filePath = item.FilePath;
				if (!File.Exists(filePath)) {
					MessageBoxService.ShowError($"File does not exist.\n{filePath}");
					return;
				}
				HandleFilePath(filePath);
			}
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(MainViewModel));
			MessageBoxService.ShowError("Opening file failed.", ex);
		}
	}
	private bool CanOpenFile(RecentFileItemModel? item) => item != null && item.FilePath.IsNotBlank();

	private DelegateCommand? openPastedFilePathCommand;
	public IDelegateCommand OpenPastedFilePathCommand => openPastedFilePathCommand ??= new(OpenPastedFilePath);
	private void OpenPastedFilePath() {
		try {
			if (Clipboard.ContainsFileDropList()) {
				StringCollection fileList = Clipboard.GetFileDropList();
				foreach (string? filePath in fileList) {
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
			MessageBoxService.ShowError("Opening file failed.", ex);
		}
	}

	public void HandleFilePath(string? filePath) {
		if (filePath.IsBlank() || !File.Exists(filePath) || !AppConfig.ValidExtensionsSet.Contains(Path.GetExtension(filePath))) {
			return;
		}

		string fullPath = Path.GetFullPath(filePath);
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
		DispatcherService.Invoke(AppHelper.ReleaseRAM);
	}

	private DelegateCommand<TabItemViewModel>? closeCommand;
	public IDelegateCommand CloseCommand => closeCommand ??= new(Close, CanClose);
	private void Close(TabItemViewModel? item) {
		if (item is not null && CanClose(item)) {
			if (appSettingsService.Model.ConfirmOnClosingSingleTab
				&& !MessageBoxService.ShowOkCancelQuestion($"Are you sure to close ({item.FileName})?")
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
			if (appSettingsService.Model.ConfirmOnClosingOtherTabs &&
				!MessageBoxService.ShowOkCancelQuestion($"Are you sure to close all others except ({item.FileName})?")
			) {
				return;
			}

			TabItemViewModel[] others = [.. TabItems.Where(x => x != item)];
			foreach (TabItemViewModel other in others) {
				other.Dispose();
				TabItems.Remove(other);
			}
			DispatcherService.Invoke(AppHelper.ReleaseRAM);
		}
	}
	private bool CanCloseOthers(TabItemViewModel? item) => item != null && TabItems.Count > 1;

	private DelegateCommand<TabItemViewModel>? closeAllCommand;
	public IDelegateCommand CloseAllCommand => closeAllCommand ??= new(CloseAll, CanCloseAll);
	private void CloseAll(TabItemViewModel? item) {
		if (CanCloseAll(item)) {
			if (appSettingsService.Model.ConfirmOnClosingAllTabs &&
				!MessageBoxService.ShowOkCancelQuestion("Are you sure to close all files?")
			) {
				return;
			}

			foreach (TabItemViewModel tab in TabItems) {
				tab.Dispose();
			}
			TabItems.Clear();
			DispatcherService.Invoke(AppHelper.ReleaseRAM);
		}
	}
	private bool CanCloseAll(TabItemViewModel? item) => TabItems.IsNotEmpty();

	private DelegateCommand<TabItemViewModel>? copyFilePathCommand;
	public IDelegateCommand CopyFilePathCommand => copyFilePathCommand ??= new(CopyFilePath, CanCopyFilePath);
	private void CopyFilePath(TabItemViewModel? item) {
		if (item is not null) {
			item.FilePath.CopyToClipboard();
		}
	}
	private bool CanCopyFilePath(TabItemViewModel? item) => item != null;

	private DelegateCommand<TabItemViewModel>? copyFileNameCommand;
	public IDelegateCommand CopyFileNameCommand => copyFileNameCommand ??= new(CopyFileName, CanCopyFileName);
	private void CopyFileName(TabItemViewModel? item) {
		if (item is not null) {
			item.FileName.CopyToClipboard();
		}
	}
	private bool CanCopyFileName(TabItemViewModel? item) => item != null;

	private DelegateCommand<TabItemViewModel>? openInFileExplorerCommand;
	public IDelegateCommand OpenInFileExplorerCommand => openInFileExplorerCommand ??= new(OpenInFileExplorer, CanOpenInFileExplorer);
	private void OpenInFileExplorer(TabItemViewModel? item) {
		if (item is not null) {
			RevealFileInExplorer(item.FilePath);
		}
	}
	private bool CanOpenInFileExplorer(TabItemViewModel? item) => item != null;

	public static void RevealFileInExplorer(string path) {
		if (path.IsBlank()) {
			return;
		}

		try {
			string fullPath = Path.GetFullPath(path);
			if (File.Exists(fullPath)) {
				ProcessStartInfo psi = new() {
					FileName = "explorer.exe",
					Arguments = $"/select,\"{fullPath}\"",
					UseShellExecute = false,
				};
				Process.Start(psi);
				return;
			}

			string? dir = Path.GetDirectoryName(fullPath);
			if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) {
				ProcessStartInfo psi = new() {
					FileName = "explorer.exe",
					Arguments = $"\"{dir}\"",
					UseShellExecute = false,
				};
				Process.Start(psi);
			}
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(MainViewModel));
		}
	}

	private DelegateCommand<TabItemViewModel>? viewFileInfoCommand;
	public IDelegateCommand ViewFileInfoCommand => viewFileInfoCommand ??= new(ViewFileInfo, CanViewFileInfo);
	private void ViewFileInfo(TabItemViewModel? item) {
		if (item is not null) {
			FileInfoDialogParameter parameter = new(item.FileInfo);
			FileInfoDialogService.ShowDialog(this, parameter);
		}
	}
	private bool CanViewFileInfo(TabItemViewModel? item) => item != null;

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

	private DelegateCommand<MouseButtonEventArgs>? tabItemMouseDownCommand;
	public IDelegateCommand TabItemMouseDownCommand => tabItemMouseDownCommand ??= new(TabItemMouseDown);
	private void TabItemMouseDown(MouseButtonEventArgs? args) {
		if (args is null) {
			return;
		}
		if (args.ChangedButton is MouseButton.Middle
			&& args.Source is FrameworkElement { DataContext: TabItemViewModel tabItemViewModel }
		) {
			Close(tabItemViewModel);
			args.Handled = true;
		}
	}

	private DelegateCommand? clearAllRecentFilesCommand;
	public IDelegateCommand ClearAllRecentFilesCommand => clearAllRecentFilesCommand ??= new(ClearAllRecentFiles, CanClearAllRecentFiles);
	private void ClearAllRecentFiles() {
		if (CanClearAllRecentFiles()) {
			if (MessageBoxService.ShowOkCancelQuestion("Are you sure to clear all recent files list?")) {
				RecentFilesService.ClearAllRecords();
			}
		}
	}
	private bool CanClearAllRecentFiles() => !RecentFilesService.IsEmpty;

	private DelegateCommand? openAppSettingsCommand;
	public IDelegateCommand OpenAppSettingsCommand => openAppSettingsCommand ??= new(OpenAppSettings);
	private void OpenAppSettings() {
		AppSettingsDialogService.ShowOKCancel(this, new object());
	}

	private DelegateCommand? exitCommand;
	public IDelegateCommand ExitCommand => exitCommand ??= new(Exit);
	private void Exit() {
		application.TotalShutdown();
	}

	private DelegateCommand? configHighlightCommand;
	public IDelegateCommand ConfigHighlightCommand => configHighlightCommand ??= new(ConfigHighlight);
	private void ConfigHighlight() {
		ConfigHighlightDialogService.ShowOKCancel(this, null);
	}

	private DelegateCommand? openSourceLibrariesCommand;
	public IDelegateCommand OpenSourceLibrariesCommand => openSourceLibrariesCommand ??= new(OpenSourceLibraries);
	private void OpenSourceLibraries() {
		LibrariesDialogService.ShowDialog(this, null);
	}

	private DelegateCommand? sourceCodeCommand;
	public IDelegateCommand SourceCodeCommand => sourceCodeCommand ??= new(SourceCode);
	private void SourceCode() {
		SourceCodeDialogService.ShowDialog(this, null);
	}

	private DelegateCommand? aboutCommand;
	public IDelegateCommand AboutCommand => aboutCommand ??= new(About);
	private void About() {
		AboutDialogService.ShowDialog(this, new AboutDialogParameter());
	}
}