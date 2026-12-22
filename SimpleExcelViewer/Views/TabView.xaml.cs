using DevExpress.Mvvm;
using RW.Base.WPF.ViewModelServices;
using SimpleExcelViewer.Services;
using SimpleExcelViewer.ViewModels;
using SimpleExcelViewer.ViewModelServices;
using SimpleExcelViewer.Views.Dialogs;
using System.Windows.Controls;
using System.Windows.Input;

namespace SimpleExcelViewer.Views;

public partial class TabView : UserControl {
	private TabItemViewModel? _boundItem;

	public TabView() {
		InitializeComponent();
	}

	internal void BindTabItemEvents(TabItemViewModel? item) {
		if (ReferenceEquals(_boundItem, item)) {
			return;
		}
		if (_boundItem != null) {
			_boundItem.RequestFocusSearchBox -= FocusSearchBox;
			_boundItem.RequestFocusGrid -= FocusGrid;
		}
		_boundItem = item;
		if (_boundItem != null) {
			_boundItem.RequestFocusSearchBox += FocusSearchBox;
			_boundItem.RequestFocusGrid += FocusGrid;
		}
	}

	public void FocusSearchBox() {
		_ = Dispatcher.BeginInvoke(() => {
			SearchTextBox.Focus();
			SearchTextBox.SelectAll();
		});
	}

	public void FocusGrid() {
		_ = Dispatcher.BeginInvoke(() => {
			MainFastGridControl.Focus();
		});
	}

	public void DisposeGrid() {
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
}

internal class TabViewModel(IAppSettingsService appSettingsService) : ViewModelBase {
	private IMessageBoxServiceEx MessageBoxService => GetService<IMessageBoxServiceEx>();
	public IUIObjectService<TabView> UserControlService => GetService<ITypedUIObjectService>(nameof(UserControlService)).As<TabView>();
	public IDialogServiceEx ManageColumnsDialogService => GetService<IDialogServiceEx>(nameof(ManageColumnsDialogService));

	public new TabItemViewModel Parameter {
		get => GetProperty(() => Parameter);
		private set => SetProperty(() => Parameter, value);
	}

	public MainViewModel MainViewModel {
		get => GetProperty(() => MainViewModel);
		private set => SetProperty(() => MainViewModel, value);
	}

	private bool _initialized;

	protected override void OnParameterChanged(object parameter) {
		base.OnParameterChanged(parameter);
		Parameter = (TabItemViewModel)parameter;
		TryInitialize();
	}

	protected override void OnParentViewModelChanged(object parentViewModel) {
		base.OnParentViewModelChanged(parentViewModel);
		MainViewModel = (MainViewModel)parentViewModel;
		TryInitialize();
	}

	private async void TryInitialize() {
		if (_initialized || Parameter is null || MainViewModel is null) {
			return;
		}
		_initialized = true;

		UserControlService.Object.BindTabItemEvents(Parameter);
		await Parameter.LoadAsync();
		UserControlService.Object.FocusGrid();
	}

	private DelegateCommand? manageColumnsCommand;
	public IDelegateCommand ManageColumnsCommand => manageColumnsCommand ??= new(ManageColumns, CanManageColumns);
	private void ManageColumns() {
		if (CanManageColumns()) {
			ManageColumnsDialogParameter parameter = new(Parameter.TableModel!);
			if (ManageColumnsDialogService.ShowOKCancel(this, parameter)) {
				parameter.TableModel.UpdateColumns(parameter.Result);
			}
		}
	}
	private bool CanManageColumns() => Parameter?.TableModel is not null;

	private DelegateCommand? autoColumnsWidthCommand;
	public IDelegateCommand AutoColumnsWidthCommand => autoColumnsWidthCommand ??= new(AutoColumnsWidth, CanAutoColumnsWidth);
	private void AutoColumnsWidth() {
		if (CanAutoColumnsWidth()) {
			Parameter?.TableModel?.AutoColumnWidth();
		}
	}
	private bool CanAutoColumnsWidth() => Parameter?.TableModel is not null;

	private DelegateCommand? toggleSearchCommand;
	public IDelegateCommand ToggleSearchCommand => toggleSearchCommand ??= new(ToggleSearch, () => Parameter?.TableModel is not null);
	private void ToggleSearch() {
		if (Parameter is null) {
			return;
		}
		if (Parameter.IsSearchOpen) {
			Parameter.CloseSearch();
		} else {
			Parameter.OpenSearch();
		}
	}

	private DelegateCommand? findNextCommand;
	public IDelegateCommand FindNextCommand => findNextCommand ??= new(() => Parameter?.FindNext(), () => Parameter is { IsSearchOpen: true });

	private DelegateCommand? findPreviousCommand;
	public IDelegateCommand FindPreviousCommand => findPreviousCommand ??= new(() => Parameter?.FindPrevious(), () => Parameter is { IsSearchOpen: true });

	private DelegateCommand? closeSearchCommand;
	public IDelegateCommand CloseSearchCommand => closeSearchCommand ??= new(() => Parameter?.CloseSearch());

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
				&& !MessageBoxService.ShowOkCancelQuestion($"Are you sure to cancel loading of ({Parameter.FileName})?")
			) {
				return;
			}
			MainViewModel.CloseItem(Parameter);
		}
	}
	private bool CanCancelLoading() => Parameter != null && (Parameter.IsLoading || Parameter.IsBackgroundIndexing);
}