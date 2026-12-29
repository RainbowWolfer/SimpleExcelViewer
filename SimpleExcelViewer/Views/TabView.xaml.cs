using Microsoft.Win32;
using RW.Common.WPF.Helpers;
using SimpleExcelViewer.Enums;
using SimpleExcelViewer.Interfaces;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.Models;
using SimpleExcelViewer.Mvvm;
using SimpleExcelViewer.Services;
using SimpleExcelViewer.Utilities;
using SimpleExcelViewer.ViewModels;
using SimpleExcelViewer.ViewModelServices;
using SimpleExcelViewer.Views.Dialogs;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace SimpleExcelViewer.Views;

public partial class TabView : UserControl {
	private readonly TabViewModel viewModel;
	private TabItemViewModel? _boundItem;

	public TabView() {
		InitializeComponent();
		viewModel = new TabViewModel(this);
		DataContext = viewModel;
		ThemeManager.ApplyGridTheme(MainFastGridControl);
		ThemeManager.Instance.ThemeChanged += OnThemeChanged;
	}

	internal void Initialize(MainViewModel owner, TabItemViewModel item) {
		viewModel.Initialize(owner, item);
	}

	private void OnThemeChanged() {
		ThemeManager.ApplyGridTheme(MainFastGridControl);
	}

	internal void BindTabItemEvents(TabItemViewModel? item) {
		if (ReferenceEquals(_boundItem, item)) {
			return;
		}
		if (_boundItem != null) {
			_boundItem.RequestFocusSearchBox -= FocusSearchBox;
			_boundItem.RequestFocusFilterBox -= FocusFilterBox;
			_boundItem.RequestFocusGoToBox -= FocusGoToBox;
			_boundItem.RequestFocusGrid -= FocusGrid;
		}
		_boundItem = item;
		if (_boundItem != null) {
			_boundItem.RequestFocusSearchBox += FocusSearchBox;
			_boundItem.RequestFocusFilterBox += FocusFilterBox;
			_boundItem.RequestFocusGoToBox += FocusGoToBox;
			_boundItem.RequestFocusGrid += FocusGrid;
		}
	}

	private void FocusTextBox(TextBox box) {
		_ = Dispatcher.BeginInvoke(() => {
			box.Focus();
			box.SelectAll();
		});
	}

	public void FocusSearchBox() => FocusTextBox(SearchTextBox);

	public void FocusFilterBox() => FocusTextBox(FilterTextBox);

	public void FocusGoToBox() => FocusTextBox(GoToTextBox);

	public void FocusGrid() {
		_ = Dispatcher.BeginInvoke(() => MainFastGridControl.Focus());
	}

	public void DisposeGrid() {
		ThemeManager.Instance.ThemeChanged -= OnThemeChanged;
		BindTabItemEvents(null);
		MainFastGridControl.Dispose();
	}

	private void SearchTextBox_PreviewKeyDown(object sender, KeyEventArgs e) {
		if (_boundItem is null) {
			return;
		}
		if (e.Key is Key.Enter or Key.Return) {
			if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) {
				_boundItem.FindPrevious();
			} else {
				_boundItem.FindNext();
			}
			e.Handled = true;
		} else if (e.Key == Key.Escape) {
			_boundItem.CloseSearch();
			e.Handled = true;
		}
	}

	private void FilterTextBox_PreviewKeyDown(object sender, KeyEventArgs e) {
		if (_boundItem is not null && e.Key == Key.Escape) {
			_boundItem.CloseFilter();
			e.Handled = true;
		}
	}

	private void GoToTextBox_PreviewKeyDown(object sender, KeyEventArgs e) {
		if (_boundItem is null) {
			return;
		}
		if (e.Key is Key.Enter or Key.Return) {
			// 先推送文本框内容再跳转（UpdateSourceTrigger=PropertyChanged 已实时同步）
			_boundItem.ConfirmGoTo();
			e.Handled = true;
		} else if (e.Key == Key.Escape) {
			_boundItem.IsGoToOpen = false;
			e.Handled = true;
		}
	}

	private void GoToPopup_Opened(object sender, EventArgs e) {
		FocusGoToBox();
	}

	private void OpenAsButton_Click(object sender, RoutedEventArgs e) {
		ShowOpenAsMenu(sender as UIElement ?? OpenAsButton);
	}

	internal void ShowOpenAsMenu(UIElement? target = null) {
		if (DataContext is TabViewModel vm) {
			vm.RefreshOpenAsOptions();
		}
		ContextMenu? menu = OpenAsButton.ContextMenu;
		if (menu is null) {
			return;
		}
		UIElement anchor = target ?? OpenAsButton;
		menu.PlacementTarget = anchor;
		if (ReferenceEquals(anchor, OpenAsButton)) {
			menu.Placement = PlacementMode.Custom;
			menu.CustomPopupPlacementCallback = PlaceMenuBelowRightAligned;
		} else {
			menu.Placement = PlacementMode.Top;
			menu.CustomPopupPlacementCallback = null;
		}
		menu.DataContext = DataContext;
		menu.IsOpen = true;
	}

	private static CustomPopupPlacement[] PlaceMenuBelowRightAligned(Size popupSize, Size targetSize, Point offset) {
		Point rightAligned = new(targetSize.Width - popupSize.Width, targetSize.Height + 2);
		Point leftAligned = new(0, targetSize.Height + 2);
		return [
			new CustomPopupPlacement(rightAligned, PopupPrimaryAxis.Horizontal),
			new CustomPopupPlacement(leftAligned, PopupPrimaryAxis.Horizontal),
		];
	}

	private void DetailThumb_DragDelta(object sender, DragDeltaEventArgs e) {
		if (DataContext is TabViewModel vm) {
			double maxAllowed = Math.Max(220, Math.Min(ActualWidth - 220, ActualWidth * 0.55));
			vm.DetailPanelWidth = Math.Clamp(vm.DetailPanelWidth - e.HorizontalChange, 200, maxAllowed);
		}
	}

	private void TabView_SizeChanged(object sender, SizeChangedEventArgs e) {
		if (e.WidthChanged && ActualWidth > 420 && DataContext is TabViewModel vm) {
			double maxAllowed = Math.Max(220, Math.Min(ActualWidth - 220, ActualWidth * 0.55));
			if (vm.DetailPanelWidth > maxAllowed) {
				vm.DetailPanelWidth = maxAllowed;
			}
		}
	}

	private void ToolbarScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e) {
		if (sender is ScrollViewer sv && sv.ScrollableWidth > 0) {
			sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta);
			e.Handled = true;
		}
	}
}

/// <summary>“打开为”菜单项：指定编码或分隔符重新打开（两者为 null 时无意义）。</summary>
internal sealed record OpenAsOption(string Name, Encoding? Encoding, char? Delimiter, bool IsCurrent);

internal class TabViewModel : BindableBase {
	private readonly TabView hostView;
	private readonly IAppSettingsService appSettingsService = AppSettingsService.Instance;

	public static IReadOnlyList<ColumnHeaderType> ColumnHeaderTypes { get; } = Enum.GetValues<ColumnHeaderType>();

	public TabItemViewModel Parameter {
		get => GetValue<TabItemViewModel>();
		private set => SetValue(value);
	}

	public MainViewModel MainViewModel {
		get => GetValue<MainViewModel>();
		private set => SetValue(value);
	}

	public double DetailPanelWidth {
		get => GetValue<double>();
		set => SetValue(value);
	}

	public IReadOnlyList<OpenAsOption> EncodingOptions {
		get => GetValue<IReadOnlyList<OpenAsOption>>() ?? [];
		private set => SetValue(value);
	}

	public IReadOnlyList<OpenAsOption> DelimiterOptions {
		get => GetValue<IReadOnlyList<OpenAsOption>>() ?? [];
		private set => SetValue(value);
	}

	private bool _initialized;

	public TabViewModel(TabView hostView) {
		this.hostView = hostView;
		DetailPanelWidth = 360;
		EncodingOptions = [];
		DelimiterOptions = [];
	}

	public async void Initialize(MainViewModel mainViewModel, TabItemViewModel parameter) {
		if (_initialized) {
			return;
		}
		_initialized = true;
		MainViewModel = mainViewModel;
		Parameter = parameter;

		hostView.BindTabItemEvents(Parameter);
		Parameter.ExportRequested += OnExportRequested;
		Parameter.OpenAsRequested += OnOpenAsRequested;
		Parameter.Disposed += OnParameterDisposed;
		await Parameter.LoadAsync();
		hostView.FocusGrid();
	}

	private void OnExportRequested() => _ = ExportAsync();

	private void OnOpenAsRequested(UIElement? target) => hostView.ShowOpenAsMenu(target);

	private void OnParameterDisposed() {
		if (Parameter is not null) {
			Parameter.ExportRequested -= OnExportRequested;
			Parameter.OpenAsRequested -= OnOpenAsRequested;
			Parameter.Disposed -= OnParameterDisposed;
		}
	}

	/// <summary>打开“打开为”菜单前刷新选项（标记当前生效的编码 / 分隔符）。</summary>
	public void RefreshOpenAsOptions() {
		TableOpenOptions options = Parameter?.OpenOptions ?? TableOpenOptions.Default;
		int currentCodePage = options.Encoding?.CodePage ?? -1;
		List<OpenAsOption> encodings = [new OpenAsOption(L.Get("OpenAs_AutoDetect"), null, null, options.Encoding is null)];
		foreach (Encoding enc in TextEncodingDetector.CommonEncodings) {
			encodings.Add(new OpenAsOption(TextEncodingDetector.GetDisplayName(enc), enc, null, enc.CodePage == currentCodePage));
		}
		EncodingOptions = encodings;

		char? currentDelimiter = options.Delimiter;
		DelimiterOptions = [
			new OpenAsOption(L.Get("OpenAs_AutoDetect"), null, '\0', currentDelimiter is null),
			new OpenAsOption(L.Get("Delimiter_Comma"), null, ',', currentDelimiter == ','),
			new OpenAsOption(L.Get("Delimiter_Tab"), null, '\t', currentDelimiter == '\t'),
			new OpenAsOption(L.Get("Delimiter_Semicolon"), null, ';', currentDelimiter == ';'),
			new OpenAsOption(L.Get("Delimiter_Pipe"), null, '|', currentDelimiter == '|'),
		];
	}

	private DelegateCommand<OpenAsOption>? reopenWithOptionCommand;
	public IDelegateCommand ReopenWithOptionCommand => reopenWithOptionCommand ??= new(ReopenWithOption);
	private async void ReopenWithOption(OpenAsOption? option) {
		if (option is null || Parameter is null) {
			return;
		}
		TableOpenOptions current = Parameter.OpenOptions;
		TableOpenOptions next = option.Delimiter is char d
			? current with { Delimiter = d == '\0' ? null : d }
			: current with { Encoding = option.Encoding };
		await Parameter.ReopenAsync(next);
	}

	private DelegateCommand? toggleHeaderRowCommand;
	public IDelegateCommand ToggleHeaderRowCommand => toggleHeaderRowCommand ??= new(async () => {
		if (Parameter is not null) {
			await Parameter.ReopenAsync(Parameter.OpenOptions with { HasHeaderRow = !Parameter.OpenOptions.HasHeaderRow });
		}
	});

	private DelegateCommand? resetOpenOptionsCommand;
	public IDelegateCommand ResetOpenOptionsCommand => resetOpenOptionsCommand ??= new(async () => {
		if (Parameter is not null) {
			await Parameter.ReopenAsync(TableOpenOptions.Default);
		}
	});

	private DelegateCommand? manageColumnsCommand;
	public IDelegateCommand ManageColumnsCommand => manageColumnsCommand ??= new(ManageColumns, CanUseTable);
	private void ManageColumns() {
		if (CanUseTable()) {
			ManageColumnsDialogParameter parameter = new(Parameter.TableModel!);
			if (DialogService.ShowOKCancel<ManageColumnsDialog>(this, parameter)) {
				parameter.TableModel.ApplyColumnConfiguration(parameter.VisibleColumns, parameter.AlignmentOverrides);
			}
		}
	}

	private bool CanUseTable() => Parameter?.TableModel is not null;

	private DelegateCommand? autoColumnsWidthCommand;
	public IDelegateCommand AutoColumnsWidthCommand => autoColumnsWidthCommand ??= new(() => Parameter?.TableModel?.AutoColumnWidth(), CanUseTable);

	private DelegateCommand? toggleSearchCommand;
	public IDelegateCommand ToggleSearchCommand => toggleSearchCommand ??= new(() => {
		if (Parameter is null) {
			return;
		}
		if (Parameter.IsSearchOpen) {
			Parameter.CloseSearch();
		} else {
			Parameter.OpenSearch();
		}
	}, CanUseTable);

	private DelegateCommand? toggleFilterCommand;
	public IDelegateCommand ToggleFilterCommand => toggleFilterCommand ??= new(() => {
		if (Parameter is null) {
			return;
		}
		if (Parameter.IsFilterOpen) {
			Parameter.CloseFilter();
		} else {
			Parameter.OpenFilter();
		}
	}, CanUseTable);

	private DelegateCommand? goToCommand;
	public IDelegateCommand GoToCommand => goToCommand ??= new(() => Parameter?.OpenGoTo(), CanUseTable);

	private DelegateCommand? confirmGoToCommand;
	public IDelegateCommand ConfirmGoToCommand => confirmGoToCommand ??= new(() => Parameter?.ConfirmGoTo());

	private DelegateCommand? closeGoToCommand;
	public IDelegateCommand CloseGoToCommand => closeGoToCommand ??= new(() => {
		if (Parameter is not null) {
			Parameter.IsGoToOpen = false;
		}
	});

	private DelegateCommand? findNextCommand;
	public IDelegateCommand FindNextCommand => findNextCommand ??= new(() => Parameter?.FindNext(), () => Parameter is { IsSearchOpen: true });

	private DelegateCommand? findPreviousCommand;
	public IDelegateCommand FindPreviousCommand => findPreviousCommand ??= new(() => Parameter?.FindPrevious(), () => Parameter is { IsSearchOpen: true });

	private DelegateCommand? closeSearchCommand;
	public IDelegateCommand CloseSearchCommand => closeSearchCommand ??= new(() => Parameter?.CloseSearch());

	private DelegateCommand? clearSearchQueryCommand;
	public IDelegateCommand ClearSearchQueryCommand => clearSearchQueryCommand ??= new(() => {
		if (Parameter is not null) {
			Parameter.SearchQuery = string.Empty;
			hostView.FocusSearchBox();
		}
	});

	private DelegateCommand? closeFilterCommand;
	public IDelegateCommand CloseFilterCommand => closeFilterCommand ??= new(() => Parameter?.CloseFilter());

	private DelegateCommand? clearFilterCommand;
	public IDelegateCommand ClearFilterCommand => clearFilterCommand ??= new(() => Parameter?.RequestClearFilter());

	private DelegateCommand? copyDetailCommand;
	public IDelegateCommand CopyDetailCommand => copyDetailCommand ??= new(() => Parameter?.DetailText?.CopyToClipboard());

	private DelegateCommand? closeDetailCommand;
	public IDelegateCommand CloseDetailCommand => closeDetailCommand ??= new(() => {
		if (Parameter is not null) {
			Parameter.IsDetailOpen = false;
		}
	});

	private DelegateCommand? dismissFileChangedCommand;
	public IDelegateCommand DismissFileChangedCommand => dismissFileChangedCommand ??= new(() => Parameter?.AcknowledgeFileChanged());

	private DelegateCommand? enableFollowTailCommand;
	public IDelegateCommand EnableFollowTailCommand => enableFollowTailCommand ??= new(() => {
		if (Parameter is not null) {
			Parameter.FollowTail = true;
		}
	});

	private AsyncCommand? exportCommand;
	public IDelegateCommand ExportCommand => exportCommand ??= new(ExportAsync, CanUseTable);
	private async Task ExportAsync() {
		if (Parameter?.TableModel is null) {
			return;
		}
		SaveFileDialog dialog = new() {
			Filter = L.Get("Export_Filter"),
			DefaultExt = "csv",
			FileName = Path.GetFileNameWithoutExtension(Parameter.FileName) + "_view",
		};
		if (dialog.ShowDialog(Window.GetWindow(hostView) ?? DialogService.ResolveActiveOwnerWindow()) != true) {
			return;
		}
		string target = dialog.FileName;
		if (string.Equals(Path.GetFullPath(target), Parameter.FilePath, StringComparison.OrdinalIgnoreCase)) {
			AppMessageBox.ShowError(L.Get("Export_SameFile"));
			return;
		}
		try {
			await Parameter.ExportViewAsync(target);
			MainView.RevealFileInExplorer(target);
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(TabViewModel));
			AppMessageBox.ShowError(L.Get("Export_Failed"), ex);
		}
	}

	private AsyncCommand? retryLoadCommand;
	public IDelegateCommand RetryLoadCommand => retryLoadCommand ??= new(async () => {
		if (Parameter != null) {
			await Parameter.LoadAsync();
		}
	});

	private DelegateCommand? interruptAndShowCommand;
	public IDelegateCommand InterruptAndShowCommand => interruptAndShowCommand ??= new(() => Parameter?.Interrupt());

	private DelegateCommand? cancelLoadingCommand;
	public IDelegateCommand CancelLoadingCommand => cancelLoadingCommand ??= new(CancelLoading, CanCancelLoading);
	private void CancelLoading() {
		if (CanCancelLoading()) {
			if (appSettingsService.Model.ConfirmOnCancelLoading
				&& !AppMessageBox.ShowOkCancelQuestion(L.Format("Confirm_CancelLoading", Parameter.FileName))
			) {
				return;
			}
			MainViewModel.CloseItem(Parameter);
		}
	}
	private bool CanCancelLoading() => Parameter != null && (Parameter.IsLoading || Parameter.IsBackgroundIndexing);
}
