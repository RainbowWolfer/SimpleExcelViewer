using DevExpress.Mvvm;
using DevExpress.Mvvm.UI;
using FastWpfGrid;
using RW.Base.WPF.Extensions;
using RW.Base.WPF.ViewModels;
using RW.Common.WPF.Helpers;
using SimpleExcelViewer.Enums;
using SimpleExcelViewer.Interfaces;
using SimpleExcelViewer.Models;
using SimpleExcelViewer.Services;
using SimpleExcelViewer.Views;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace SimpleExcelViewer.ViewModels;

internal sealed class SheetTabViewModel : BindableBase, IDisposable {
	public int Index { get; }
	public string SheetName { get; }
	public TableModel TableModel { get; }

	public SheetTabViewModel(int index, ITableData data, RegexConfigModel? regexConfig) {
		Index = index;
		SheetName = data.SheetName;
		TableModel = new TableModel(data);
		TableModel.UpdateRegexConfig(regexConfig);
	}

	public void Dispose() {
		TableModel.Dispose();
	}
}

internal sealed class TabItemViewModel : BindableBase, IDisposable {
	private readonly IRegexConfigService _regexConfigService;
	private ITableBook? _tableBook;
	private CancellationTokenSource? _openCts;
	private bool _disposed;
	private int? _lastMatchDataRow;
	private int? _lastMatchDataCol;

	public string FilePath { get; }
	public string FileName { get; }
	public FileInfo FileInfo { get; }

	public event Action? RequestFocusSearchBox;
	public event Action? RequestFocusGrid;

	public ObservableCollection<SheetTabViewModel> Sheets { get; } = [];

	public bool HasMultipleSheets {
		get => GetProperty(() => HasMultipleSheets);
		private set => SetProperty(() => HasMultipleSheets, value);
	}

	public SheetTabViewModel? SelectedSheet {
		get => GetProperty(() => SelectedSheet);
		set {
			if (SetProperty(() => SelectedSheet, value) && value != null) {
				_tableBook?.PrioritizeSheet(value.Index);
				TableModel = value.TableModel;
				TableModel.IsTransposed = IsTransposed;
				TableModel.ColumnHeaderType = ColumnHeaderType;
				_lastMatchDataRow = null;
				_lastMatchDataCol = null;
				ApplySearchHighlightOnly();
			}
		}
	}

	public TableModel? TableModel {
		get => GetProperty(() => TableModel);
		private set => SetProperty(() => TableModel, value);
	}

	public bool IsLoading {
		get => GetProperty(() => IsLoading);
		set => SetProperty(() => IsLoading, value);
	}

	public bool IsBackgroundIndexing {
		get => GetProperty(() => IsBackgroundIndexing);
		private set => SetProperty(() => IsBackgroundIndexing, value);
	}

	public double? BackgroundProgress {
		get => GetProperty(() => BackgroundProgress);
		private set => SetProperty(() => BackgroundProgress, value);
	}

	public string BackgroundStatusText {
		get => GetProperty(() => BackgroundStatusText);
		private set => SetProperty(() => BackgroundStatusText, value);
	}

	public string FileFormatSummary {
		get => GetProperty(() => FileFormatSummary);
		private set => SetProperty(() => FileFormatSummary, value);
	}

	public string ErrorMessage {
		get => GetProperty(() => ErrorMessage);
		set {
			SetProperty(() => ErrorMessage, value);
			HasError = !string.IsNullOrEmpty(value);
		}
	}

	public bool HasError {
		get => GetProperty(() => HasError);
		private set => SetProperty(() => HasError, value);
	}

	public bool IsInterrupted {
		get => GetProperty(() => IsInterrupted);
		set => SetProperty(() => IsInterrupted, value);
	}

	public string WarningMessage {
		get => GetProperty(() => WarningMessage);
		set => SetProperty(() => WarningMessage, value);
	}

	public bool IsTransposed {
		get => GetProperty(() => IsTransposed);
		set {
			if (SetProperty(() => IsTransposed, value) && TableModel != null) {
				TableModel.IsTransposed = value;
			}
		}
	}

	public ColumnHeaderType ColumnHeaderType {
		get => GetProperty(() => ColumnHeaderType);
		set {
			if (SetProperty(() => ColumnHeaderType, value) && TableModel != null) {
				TableModel.ColumnHeaderType = value;
			}
		}
	}

	public bool IsSearchOpen {
		get => GetProperty(() => IsSearchOpen);
		set {
			if (SetProperty(() => IsSearchOpen, value)) {
				if (!value) {
					_lastMatchDataRow = null;
					_lastMatchDataCol = null;
					SearchResultHint = string.Empty;
					TableModel?.SetSearchHighlight(null, SearchMatchCase, null, null);
					RequestFocusGrid?.Invoke();
				}
			}
		}
	}

	public string SearchQuery {
		get => GetProperty(() => SearchQuery);
		set {
			if (SetProperty(() => SearchQuery, value)) {
				_lastMatchDataRow = null;
				_lastMatchDataCol = null;
				if (string.IsNullOrEmpty(value)) {
					SearchResultHint = string.Empty;
					TableModel?.SetSearchHighlight(null, SearchMatchCase, null, null);
				} else {
					ExecuteSearch(forward: true, jumpFromCurrentCell: true);
				}
			}
		}
	}

	public bool SearchMatchCase {
		get => GetProperty(() => SearchMatchCase);
		set {
			if (SetProperty(() => SearchMatchCase, value) && !string.IsNullOrEmpty(SearchQuery)) {
				ExecuteSearch(forward: true, jumpFromCurrentCell: true);
			}
		}
	}

	public string SearchResultHint {
		get => GetProperty(() => SearchResultHint);
		private set => SetProperty(() => SearchResultHint, value);
	}

	public StatusReport StatusReport { get; } = new();

	public TabView View { get; } = new();

	public TabItemViewModel(MainViewModel mainViewModel, IRegexConfigService regexConfigService, string filePath) {
		_regexConfigService = regexConfigService;
		FilePath = filePath;
		FileName = Path.GetFileName(filePath);
		FileInfo = new FileInfo(filePath);

		_regexConfigService.RegexConfigChanged += OnRegexConfigChanged;

		ViewModelExtensions.SetParameter(View, this);
		ViewModelExtensions.SetParentViewModel(View, mainViewModel);
	}

	private void OnRegexConfigChanged(IRegexConfigService sender, EventArgs args) {
		foreach (SheetTabViewModel sheet in Sheets) {
			sheet.TableModel.UpdateRegexConfig(_regexConfigService.RegexConfigModel);
		}
	}

	public async Task LoadAsync() {
		if (IsLoading || _disposed) {
			return;
		}

		ErrorMessage = string.Empty;
		WarningMessage = string.Empty;
		IsInterrupted = false;
		FileInfo.Refresh();

		if (!File.Exists(FilePath)) {
			ErrorMessage = $"File does not exist:\n{FilePath}";
			return;
		}

		ReleaseCurrentBook();

		_openCts = new CancellationTokenSource();
		CancellationToken token = _openCts.Token;

		IsLoading = true;
		StatusReport.SetStatus("Opening instant view...");
		StatusReport.SetProgress(null);

		try {
			ITableBook book = await TableBookLoader.OpenInstantAsync(FilePath, token);
			if (_disposed) {
				book.Dispose();
				return;
			}

			_tableBook = book;
			_tableBook.StatusChanged += OnBookStatusChanged;

			FileFormatSummary = book.FormatDescription is "CSV" or "TSV"
				? $"{book.FormatDescription} · {book.EncodingDescription} · {book.DelimiterDescription}"
				: $"{book.FormatDescription} · {book.DelimiterDescription}";

			RegexConfigModel? regexModel = _regexConfigService.RegexConfigModel;
			for (int i = 0; i < book.Sheets.Count; i++) {
				Sheets.Add(new SheetTabViewModel(i, book.Sheets[i], regexModel));
			}

			HasMultipleSheets = Sheets.Count > 1;
			SelectedSheet = Sheets.FirstOrDefault();
			SyncBookBackgroundStatus();
		} catch (OperationCanceledException) {
			Debug.WriteLine("File open canceled");
		} catch (Exception ex) {
			ErrorMessage = $"Failed to open table file:\n{ex.Message}";
			DebugLog.LogHandledException(ex, nameof(TabItemViewModel));
		} finally {
			IsLoading = false;
			_openCts?.Dispose();
			_openCts = null;
		}
	}

	private void OnBookStatusChanged() {
		if (_disposed) {
			return;
		}
		Dispatcher? dispatcher = Application.Current?.Dispatcher;
		if (dispatcher is null) {
			return;
		}
		if (dispatcher.CheckAccess()) {
			SyncBookBackgroundStatus();
		} else {
			_ = dispatcher.BeginInvoke(DispatcherPriority.Background, SyncBookBackgroundStatus);
		}
	}

	private void SyncBookBackgroundStatus() {
		if (_disposed || _tableBook is null) {
			return;
		}
		IsBackgroundIndexing = _tableBook.IsBackgroundLoading;
		BackgroundProgress = _tableBook.BackgroundProgress;
		BackgroundStatusText = _tableBook.BackgroundStatus;
		StatusReport.SetProgress(_tableBook.BackgroundProgress);
		StatusReport.SetStatus(_tableBook.BackgroundStatus);
		if (_tableBook.IsInterrupted) {
			IsInterrupted = true;
			WarningMessage = "Partial data: Background loading was interrupted.";
		}
	}

	public void OpenSearch() {
		IsSearchOpen = true;
		ApplySearchHighlightOnly();
		RequestFocusSearchBox?.Invoke();
	}

	public void CloseSearch() {
		IsSearchOpen = false;
	}

	public void FindNext() => ExecuteSearch(forward: true, jumpFromCurrentCell: false);

	public void FindPrevious() => ExecuteSearch(forward: false, jumpFromCurrentCell: false);

	private void ApplySearchHighlightOnly() {
		if (TableModel == null) {
			return;
		}
		if (IsSearchOpen && !string.IsNullOrEmpty(SearchQuery)) {
			TableModel.SetSearchHighlight(SearchQuery, SearchMatchCase, _lastMatchDataRow, _lastMatchDataCol);
		} else {
			TableModel.SetSearchHighlight(null, SearchMatchCase, null, null);
		}
	}

	private void ExecuteSearch(bool forward, bool jumpFromCurrentCell) {
		TableModel? model = TableModel;
		string query = SearchQuery;
		if (model is null || string.IsNullOrEmpty(query)) {
			SearchResultHint = string.Empty;
			model?.SetSearchHighlight(null, SearchMatchCase, null, null);
			return;
		}

		int startDataRow;
		int startDataCol;

		if (!jumpFromCurrentCell && _lastMatchDataRow is int lr && _lastMatchDataCol is int lc) {
			startDataRow = lr;
			startDataCol = lc;
		} else {
			FastGridCellAddress cur = model.CurrentSelectedCell;
			if (cur.IsCell) {
				(startDataRow, startDataCol) = model.MapModelToDataAddress(cur.Row!.Value, cur.Column!.Value);
				// 搜索词刚变更时若当前格本身就匹配，允许从上一格起跳从而直接命中当前格
				if (forward && startDataCol > 0) {
					startDataCol--;
				} else if (forward && startDataRow > 0) {
					startDataRow--;
					startDataCol = Math.Max(0, model.Data.ColumnCount - 1);
				}
			} else {
				startDataRow = 0;
				startDataCol = forward ? -1 : 0;
			}
		}

		bool found = model.Data.TryFindNext(
			query,
			startDataRow,
			startDataCol,
			forward,
			SearchMatchCase,
			model.CurrentColumnMap,
			model.IsTransposed,
			out int foundDataRow,
			out int foundDataCol
		);

		if (found && model.TryMapDataToModelAddress(foundDataRow, foundDataCol, out int modelRow, out int modelCol)) {
			_lastMatchDataRow = foundDataRow;
			_lastMatchDataCol = foundDataCol;
			model.SetSearchHighlight(query, SearchMatchCase, foundDataRow, foundDataCol);
			model.SelectCell(modelRow, modelCol);
			model.BringIntoView(new SimpleCellAddress(modelCol, modelRow));
			SearchResultHint = $"R{foundDataRow + 1}:C{foundDataCol + 1}";
		} else {
			_lastMatchDataRow = null;
			_lastMatchDataCol = null;
			model.SetSearchHighlight(query, SearchMatchCase, null, null);
			SearchResultHint = "No match";
		}
	}

	public void Interrupt() {
		IsInterrupted = true;
		_openCts?.Cancel();
		_tableBook?.InterruptLoading();
		WarningMessage = "Partial data: Loading was interrupted.";
		SyncBookBackgroundStatus();
	}

	private void ReleaseCurrentBook() {
		TableModel = null;
		SelectedSheet = null;
		foreach (SheetTabViewModel sheet in Sheets) {
			sheet.Dispose();
		}
		Sheets.Clear();
		HasMultipleSheets = false;

		if (_tableBook != null) {
			_tableBook.StatusChanged -= OnBookStatusChanged;
			_tableBook.Dispose();
			_tableBook = null;
		}
	}

	public void Dispose() {
		if (_disposed) {
			return;
		}
		_disposed = true;

		_regexConfigService.RegexConfigChanged -= OnRegexConfigChanged;
		_openCts?.Cancel();
		_openCts?.Dispose();
		_openCts = null;

		ReleaseCurrentBook();
		View.DisposeGrid();
	}
}