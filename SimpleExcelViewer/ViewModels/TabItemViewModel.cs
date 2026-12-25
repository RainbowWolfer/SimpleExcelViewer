using DevExpress.Mvvm;
using FastWpfGrid;
using RW.Common.WPF.Helpers;
using SimpleExcelViewer.Enums;
using SimpleExcelViewer.Interfaces;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.Models;
using SimpleExcelViewer.Services;
using SimpleExcelViewer.Utilities;
using SimpleExcelViewer.Views;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace SimpleExcelViewer.ViewModels;

internal sealed class SheetTabViewModel : BindableBase, IDisposable {
	public int Index { get; }
	public string SheetName { get; }
	public TableModel TableModel { get; }

	public SheetTabViewModel(int index, ITableData data, RegexConfigModel? regexConfig, ITableModelHost host) {
		Index = index;
		SheetName = data.SheetName;
		TableModel = new TableModel(data) { Host = host };
		TableModel.UpdateRegexConfig(regexConfig);
	}

	public void Dispose() {
		TableModel.Dispose();
	}
}

/// <summary>过滤栏的列选项（DataColumn 为 null 表示全部可见列）。</summary>
internal sealed record FilterColumnOption(int? DataColumn, string Name);

/// <summary>单个标签页需要跨会话记住的状态。</summary>
public sealed record TabSessionState {
	public string FilePath { get; init; } = string.Empty;
	public int SheetIndex { get; init; }
	public bool IsTransposed { get; init; }
	public ColumnHeaderType ColumnHeaderType { get; init; }
	public bool FollowTail { get; init; }
	public int FirstVisibleRow { get; init; }
	public Dictionary<int, int>? ColumnWidths { get; init; }
}

internal sealed class TabItemViewModel : BindableBase, IDisposable, ITableModelHost {
	private readonly IRegexConfigService _regexConfigService;
	private readonly FileSystemWatcher? _watcher;
	private readonly DispatcherTimer _fileChangeDebounce;
	private readonly DispatcherTimer _selectionStatsDebounce;
	private ITableBook? _tableBook;
	private CancellationTokenSource? _openCts;
	private CancellationTokenSource? _searchCts;
	private CancellationTokenSource? _rowTransformCts;
	private CancellationTokenSource? _statsCts;
	private TableModel? _observedModel;
	private TabSessionState? _pendingSessionState;
	private bool _disposed;
	private bool _isFirstLoad = true;
	private SearchHit? _lastHit;
	private int? _sortColumn;
	private bool _sortAscending = true;

	public MainViewModel Owner { get; }
	public string FilePath { get; }
	public string FileName { get; }
	public FileInfo FileInfo { get; }
	public TableOpenOptions OpenOptions { get; private set; } = TableOpenOptions.Default;

	public event Action? RequestFocusSearchBox;
	public event Action? RequestFocusFilterBox;
	public event Action? RequestFocusGrid;
	public event Action? ExportRequested;
	public event Action<UIElement?>? OpenAsRequested;
	public event Action? Disposed;

	public void RaiseExportRequested() => ExportRequested?.Invoke();
	public void RaiseOpenAsRequested(UIElement? target = null) => OpenAsRequested?.Invoke(target);

	public ObservableCollection<SheetTabViewModel> Sheets { get; } = [];
	public ObservableCollection<FilterColumnOption> FilterColumnOptions { get; } = [];

	#region 基础状态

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
				_lastHit = null;
				_sortColumn = value.TableModel.SortDataColumn;
				RebuildFilterColumnOptions();
				ApplySearchHighlightOnly();
			}
		}
	}

	public TableModel? TableModel {
		get => GetProperty(() => TableModel);
		private set {
			if (SetProperty(() => TableModel, value)) {
				ObserveModel(value);
				RaisePropertyChanged(nameof(CanSortOrFilter));
			}
		}
	}

	public bool IsLoading {
		get => GetProperty(() => IsLoading);
		private set {
			if (SetProperty(() => IsLoading, value)) {
				RaisePropertyChanged(nameof(CanSortOrFilter));
			}
		}
	}

	public bool IsBackgroundIndexing {
		get => GetProperty(() => IsBackgroundIndexing);
		private set {
			if (SetProperty(() => IsBackgroundIndexing, value)) {
				RaisePropertyChanged(nameof(CanSortOrFilter));
			}
		}
	}

	public bool IsBusy {
		get => GetProperty(() => IsBusy);
		private set => SetProperty(() => IsBusy, value);
	}

	public string BusyText {
		get => GetProperty(() => BusyText);
		private set => SetProperty(() => BusyText, value);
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
		private set {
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
		private set => SetProperty(() => IsInterrupted, value);
	}

	public string WarningMessage {
		get => GetProperty(() => WarningMessage);
		private set => SetProperty(() => WarningMessage, value);
	}

	public bool IsTransposed {
		get => GetProperty(() => IsTransposed);
		set {
			if (SetProperty(() => IsTransposed, value) && TableModel != null) {
				TableModel.IsTransposed = value;
				_lastHit = null;
				UpdateCellDetail();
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

	public bool CanSortOrFilter => TableModel != null && !IsLoading && !IsBackgroundIndexing;

	public bool HasActiveFilter => TableModel?.IsFiltered == true;

	#endregion

	#region 文件变化 / 尾随

	public bool FollowTail {
		get => GetProperty(() => FollowTail);
		set {
			if (SetProperty(() => FollowTail, value) && value && IsFileChangedOnDisk) {
				IsFileChangedOnDisk = false;
				_ = HandleFileChangedAsync();
			}
		}
	}

	public bool IsFileChangedOnDisk {
		get => GetProperty(() => IsFileChangedOnDisk);
		private set => SetProperty(() => IsFileChangedOnDisk, value);
	}

	#endregion

	#region 搜索

	public bool IsSearchOpen {
		get => GetProperty(() => IsSearchOpen);
		set {
			if (SetProperty(() => IsSearchOpen, value)) {
				if (value) {
					ApplySearchHighlightOnly();
					RequestFocusSearchBox?.Invoke();
				} else {
					_searchCts?.Cancel();
					_lastHit = null;
					SearchResultHint = string.Empty;
					SearchHasNoMatch = false;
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
				_lastHit = null;
				if (string.IsNullOrEmpty(value)) {
					_searchCts?.Cancel();
					SearchResultHint = string.Empty;
					TableModel?.SetSearchHighlight(null, SearchMatchCase, null, null);
				} else {
					_ = ExecuteSearchAsync(forward: true, fromCurrentCell: true);
				}
			}
		}
	}

	public bool SearchMatchCase {
		get => GetProperty(() => SearchMatchCase);
		set {
			if (SetProperty(() => SearchMatchCase, value) && !string.IsNullOrEmpty(SearchQuery)) {
				_lastHit = null;
				_ = ExecuteSearchAsync(forward: true, fromCurrentCell: true);
			}
		}
	}

	public string SearchResultHint {
		get => GetProperty(() => SearchResultHint);
		private set => SetProperty(() => SearchResultHint, value);
	}

	public bool SearchHasNoMatch {
		get => GetProperty(() => SearchHasNoMatch);
		private set => SetProperty(() => SearchHasNoMatch, value);
	}

	#endregion

	#region 过滤

	public bool IsFilterOpen {
		get => GetProperty(() => IsFilterOpen);
		set {
			if (SetProperty(() => IsFilterOpen, value)) {
				if (value) {
					RebuildFilterColumnOptions();
					RequestFocusFilterBox?.Invoke();
				}
			}
		}
	}

	public string FilterText {
		get => GetProperty(() => FilterText);
		set {
			if (SetProperty(() => FilterText, value)) {
				_ = ApplyRowTransformAsync();
			}
		}
	}

	public FilterColumnOption? SelectedFilterColumn {
		get => GetProperty(() => SelectedFilterColumn);
		set {
			if (SetProperty(() => SelectedFilterColumn, value) && !string.IsNullOrEmpty(FilterText)) {
				_ = ApplyRowTransformAsync();
			}
		}
	}

	public RowFilterMode FilterMode {
		get => GetProperty(() => FilterMode);
		set {
			if (SetProperty(() => FilterMode, value) && !string.IsNullOrEmpty(FilterText)) {
				_ = ApplyRowTransformAsync();
			}
		}
	}

	public bool FilterMatchCase {
		get => GetProperty(() => FilterMatchCase);
		set {
			if (SetProperty(() => FilterMatchCase, value) && !string.IsNullOrEmpty(FilterText)) {
				_ = ApplyRowTransformAsync();
			}
		}
	}

	public string FilterResultHint {
		get => GetProperty(() => FilterResultHint);
		private set => SetProperty(() => FilterResultHint, value);
	}

	public static IReadOnlyList<RowFilterMode> FilterModes { get; } = [RowFilterMode.Contains, RowFilterMode.Equals, RowFilterMode.Regex];

	#endregion

	#region 选区统计与单元格详情

	public string SelectionStatsText {
		get => GetProperty(() => SelectionStatsText);
		private set => SetProperty(() => SelectionStatsText, value);
	}

	public bool IsDetailOpen {
		get => GetProperty(() => IsDetailOpen);
		set {
			if (SetProperty(() => IsDetailOpen, value) && value) {
				UpdateCellDetail();
			}
		}
	}

	public string DetailTitle {
		get => GetProperty(() => DetailTitle);
		private set => SetProperty(() => DetailTitle, value);
	}

	public string DetailText {
		get => GetProperty(() => DetailText);
		private set => SetProperty(() => DetailText, value);
	}

	public bool DetailIsJson {
		get => GetProperty(() => DetailIsJson);
		private set => SetProperty(() => DetailIsJson, value);
	}

	public bool DetailFormatJson {
		get => GetProperty(() => DetailFormatJson);
		set {
			if (SetProperty(() => DetailFormatJson, value)) {
				UpdateCellDetail();
			}
		}
	}

	#endregion

	public TabItemViewModel(MainViewModel owner, IRegexConfigService regexConfigService, string filePath, TabSessionState? sessionState = null) {
		Owner = owner;
		_regexConfigService = regexConfigService;
		FilePath = filePath;
		FileName = Path.GetFileName(filePath);
		FileInfo = new FileInfo(filePath);
		_pendingSessionState = sessionState;
		DetailFormatJson = true;
		FilterMode = RowFilterMode.Contains;
		if (sessionState is not null) {
			IsTransposed = sessionState.IsTransposed;
			ColumnHeaderType = sessionState.ColumnHeaderType;
			FollowTail = sessionState.FollowTail;
		}

		_regexConfigService.RegexConfigChanged += OnRegexConfigChanged;
		LocalizationManager.Instance.LanguageChanged += OnLanguageChanged;

		_fileChangeDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
		_fileChangeDebounce.Tick += (_, _) => {
			_fileChangeDebounce.Stop();
			_ = HandleFileChangedAsync();
		};
		_selectionStatsDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(80) };
		_selectionStatsDebounce.Tick += (_, _) => {
			_selectionStatsDebounce.Stop();
			_ = UpdateSelectionStatsAsync();
		};

		try {
			string? dir = Path.GetDirectoryName(filePath);
			if (!string.IsNullOrEmpty(dir)) {
				_watcher = new FileSystemWatcher(dir, FileName) {
					NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
				};
				_watcher.Changed += OnFileSystemChanged;
				_watcher.Created += OnFileSystemChanged;
				_watcher.Renamed += OnFileSystemChanged;
				_watcher.EnableRaisingEvents = true;
			}
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		}
	}

	private void OnRegexConfigChanged(IRegexConfigService sender, EventArgs args) {
		foreach (SheetTabViewModel sheet in Sheets) {
			sheet.TableModel.UpdateRegexConfig(_regexConfigService.RegexConfigModel);
		}
	}

	private void OnLanguageChanged() {
		if (_disposed) {
			return;
		}
		RefreshLocalizedTexts();
		RebuildFilterColumnOptions();
		UpdateCellDetail();
		if (!string.IsNullOrEmpty(SearchQuery)) {
			_ = ExecuteSearchAsync(forward: true, fromCurrentCell: true);
		}
		TableModel?.InvalidateAll();
	}

	#region 加载

	public Task LoadAsync() => LoadCoreAsync(OpenOptions);

	public Task ReopenAsync(TableOpenOptions options) {
		OpenOptions = options;
		return LoadCoreAsync(options);
	}

	private async Task LoadCoreAsync(TableOpenOptions options) {
		if (IsLoading || _disposed) {
			return;
		}

		TabSessionState? restoreState = _pendingSessionState ?? (_isFirstLoad ? null : CaptureSessionState());
		_pendingSessionState = null;

		ErrorMessage = string.Empty;
		WarningMessage = string.Empty;
		IsInterrupted = false;
		IsFileChangedOnDisk = false;
		FileInfo.Refresh();

		if (!File.Exists(FilePath)) {
			ErrorMessage = L.Format("Error_FileNotExist", FilePath);
			return;
		}

		ReleaseCurrentBook();

		_openCts = new CancellationTokenSource();
		CancellationToken token = _openCts.Token;
		IsLoading = true;
		BackgroundStatusText = L.Get("Status_Opening");

		try {
			Task<ITableBook> openTask = _isFirstLoad && options.IsDefault && TableBookPrefetcher.TryTake(FilePath, out Task<ITableBook> prefetched)
				? prefetched
				: TableBookLoader.OpenAsync(FilePath, options, token);
			_isFirstLoad = false;

			ITableBook book = await openTask;
			if (_disposed || token.IsCancellationRequested) {
				book.Dispose();
				return;
			}

			_tableBook = book;
			_tableBook.StatusChanged += OnBookStatusChanged;

			RegexConfigModel? regexModel = _regexConfigService.RegexConfigModel;
			for (int i = 0; i < book.Sheets.Count; i++) {
				Sheets.Add(new SheetTabViewModel(i, book.Sheets[i], regexModel, this));
			}

			HasMultipleSheets = Sheets.Count > 1;
			int sheetIndex = restoreState is null ? 0 : Math.Clamp(restoreState.SheetIndex, 0, Math.Max(0, Sheets.Count - 1));
			SelectedSheet = Sheets.ElementAtOrDefault(sheetIndex);
			if (restoreState is not null && TableModel is not null) {
				ApplyLayoutState(TableModel, restoreState);
			}
			RefreshLocalizedTexts();
		} catch (OperationCanceledException) {
			Debug.WriteLine("File open canceled");
		} catch (Exception ex) {
			ErrorMessage = L.Format("Error_OpenFailed", ex.Message);
			DebugLog.LogHandledException(ex, nameof(TabItemViewModel));
		} finally {
			IsLoading = false;
			_openCts?.Dispose();
			_openCts = null;
		}
	}

	private static void ApplyLayoutState(TableModel model, TabSessionState state) {
		FastGridLayout layout = new() {
			FirstVisibleRowScrollIndex = Math.Max(0, state.FirstVisibleRow),
			ColumnWidths = state.ColumnWidths is null ? [] : new Dictionary<int, int>(state.ColumnWidths),
		};
		model.Layout = layout;
	}

	public TabSessionState CaptureSessionState() {
		TableModel? model = TableModel;
		return new TabSessionState {
			FilePath = FilePath,
			SheetIndex = SelectedSheet?.Index ?? 0,
			IsTransposed = IsTransposed,
			ColumnHeaderType = ColumnHeaderType,
			FollowTail = FollowTail,
			FirstVisibleRow = model?.Layout.FirstVisibleRowScrollIndex ?? 0,
			ColumnWidths = model is null || model.Layout.ColumnWidths.Count == 0 ? null : new Dictionary<int, int>(model.Layout.ColumnWidths),
		};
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
		bool wasIndexing = IsBackgroundIndexing;
		IsBackgroundIndexing = _tableBook.IsBackgroundLoading;
		BackgroundProgress = _tableBook.Status.Progress;
		if (_tableBook.IsInterrupted) {
			IsInterrupted = true;
		}
		RefreshLocalizedTexts();
		if (wasIndexing && !IsBackgroundIndexing && (_sortColumn is not null || !string.IsNullOrEmpty(FilterText))) {
			_ = ApplyRowTransformAsync();
		}
	}

	private void RefreshLocalizedTexts() {
		ITableBook? book = _tableBook;
		if (book is null) {
			return;
		}

		TableLoadStatus s = book.Status;
		BackgroundStatusText = s.Stage switch {
			TableLoadStage.Indexing => L.Format("Status_Indexing", s.Rows, s.Progress ?? 0, s.MegabytesPerSecond),
			TableLoadStage.LoadingSheets => L.Format("Status_LoadingSheets", s.CompletedSheets, s.SheetCount, s.Rows),
			TableLoadStage.Completed => s.SheetCount > 1
				? L.Format("Status_LoadedSheets", s.SheetCount, s.Rows, s.ElapsedMilliseconds)
				: L.Format("Status_Loaded", s.Rows, s.ElapsedMilliseconds),
			TableLoadStage.Interrupted => L.Format("Status_Interrupted", s.Rows),
			TableLoadStage.Failed => L.Format("Status_Failed", s.ErrorMessage ?? string.Empty),
			_ => string.Empty,
		};

		if (book.Kind == TableFileKind.Delimited) {
			string delimiter = book.DetectedDelimiter switch {
				',' => L.Get("Delimiter_Comma"),
				'\t' => L.Get("Delimiter_Tab"),
				';' => L.Get("Delimiter_Semicolon"),
				'|' => L.Get("Delimiter_Pipe"),
				char c => c.ToString(),
				null => string.Empty,
			};
			string header = book.Options.HasHeaderRow ? string.Empty : " · " + L.Get("Format_NoHeader");
			FileFormatSummary = $"{book.FormatName} · {book.EncodingName} · {delimiter}{header}";
		} else if (book.Kind == TableFileKind.Excel) {
			FileFormatSummary = $"{book.FormatName} · {L.Format("Format_SheetCount", book.Sheets.Count)}";
		} else {
			FileFormatSummary = $"{book.FormatName} · {book.EncodingName}";
		}

		WarningMessage = IsInterrupted
			? L.Get("Warning_Interrupted")
			: s.Stage == TableLoadStage.Failed ? L.Format("Status_Failed", s.ErrorMessage ?? string.Empty) : string.Empty;

		if (TableModel is { } model && (model.IsFiltered || model.SortDataColumn is not null)) {
			FilterResultHint = model.IsFiltered ? L.Format("Filter_Result", model.ViewRowCount, model.Data.RowCount) : string.Empty;
		}
	}

	public void Interrupt() {
		_openCts?.Cancel();
		_tableBook?.InterruptLoading();
		IsInterrupted = true;
		SyncBookBackgroundStatus();
	}

	private void ReleaseCurrentBook() {
		_searchCts?.Cancel();
		_rowTransformCts?.Cancel();
		_statsCts?.Cancel();
		TableModel = null;
		SelectedSheet = null;
		foreach (SheetTabViewModel sheet in Sheets) {
			sheet.Dispose();
		}
		Sheets.Clear();
		HasMultipleSheets = false;
		_sortColumn = null;
		FilterResultHint = string.Empty;

		if (_tableBook != null) {
			_tableBook.StatusChanged -= OnBookStatusChanged;
			_tableBook.Dispose();
			_tableBook = null;
		}
		IsBackgroundIndexing = false;
	}

	#endregion

	#region 文件变化

	private void OnFileSystemChanged(object sender, FileSystemEventArgs e) {
		if (_disposed) {
			return;
		}
		_ = Application.Current?.Dispatcher?.BeginInvoke(DispatcherPriority.Background, () => {
			if (!_disposed) {
				_fileChangeDebounce.Stop();
				_fileChangeDebounce.Start();
			}
		});
	}

	private async Task HandleFileChangedAsync() {
		if (_disposed || IsLoading || _tableBook is null || IsBackgroundIndexing) {
			return;
		}
		if (!FollowTail) {
			FileInfo.Refresh();
			IsFileChangedOnDisk = true;
			return;
		}

		TailAppendResult result;
		try {
			result = await _tableBook.TryAppendNewDataAsync(CancellationToken.None);
		} catch (Exception ex) {
			Debug.WriteLine(ex);
			result = TailAppendResult.NeedsReload;
		}
		if (_disposed) {
			return;
		}
		FileInfo.Refresh();
		RaisePropertyChanged(nameof(FileInfo));

		if (result == TailAppendResult.NeedsReload) {
			await LoadAsync();
		} else if (result == TailAppendResult.Appended && TableModel is { } model) {
			if (model.SortDataColumn is not null || model.IsFiltered) {
				await ApplyRowTransformAsync();
			}
			int lastRow = model.ViewRowCount - 1;
			if (lastRow >= 0 && !model.IsTransposed) {
				model.BringIntoView(new SimpleCellAddress(0, lastRow));
			}
		}
	}

	public void AcknowledgeFileChanged() => IsFileChangedOnDisk = false;

	#endregion

	#region 搜索

	public void OpenSearch() {
		IsSearchOpen = true;
		ApplySearchHighlightOnly();
		RequestFocusSearchBox?.Invoke();
	}

	public void CloseSearch() => IsSearchOpen = false;

	public void FindNext() => _ = ExecuteSearchAsync(forward: true, fromCurrentCell: false);

	public void FindPrevious() => _ = ExecuteSearchAsync(forward: false, fromCurrentCell: false);

	private void ApplySearchHighlightOnly() {
		if (TableModel == null) {
			return;
		}
		if (IsSearchOpen && !string.IsNullOrEmpty(SearchQuery) && _lastHit is SearchHit hit && hit.MapIndex < TableModel.CurrentColumnMap.Count) {
			TableModel.SetSearchHighlight(SearchQuery, SearchMatchCase, TableModel.MapViewRowToData(hit.ViewRow), TableModel.CurrentColumnMap[hit.MapIndex]);
		} else if (IsSearchOpen && !string.IsNullOrEmpty(SearchQuery)) {
			TableModel.SetSearchHighlight(SearchQuery, SearchMatchCase, null, null);
		} else {
			TableModel.SetSearchHighlight(null, SearchMatchCase, null, null);
		}
	}

	/// <summary>
	/// 后台多核搜索：任何新的输入都会取消上一次尚未完成的搜索，界面线程全程零阻塞。
	/// </summary>
	private async Task ExecuteSearchAsync(bool forward, bool fromCurrentCell) {
		TableModel? model = TableModel;
		string query = SearchQuery;
		_searchCts?.Cancel();
		if (model is null || string.IsNullOrEmpty(query)) {
			SearchResultHint = string.Empty;
			model?.SetSearchHighlight(null, SearchMatchCase, null, null);
			return;
		}

		CancellationTokenSource cts = new();
		_searchCts = cts;
		bool matchCase = SearchMatchCase;
		int[] colMap = [.. model.CurrentColumnMap];
		IReadOnlyList<int>? rowMap = model.RowMap;

		int startRow;
		int startCol;
		bool includeStart;
		if (!fromCurrentCell && _lastHit is SearchHit last) {
			(startRow, startCol, includeStart) = (last.ViewRow, last.MapIndex, false);
		} else {
			FastGridCellAddress cur = model.CurrentSelectedCell;
			if (cur.IsCell) {
				(startRow, startCol) = model.MapModelToView(cur.Row!.Value, cur.Column!.Value);
				includeStart = fromCurrentCell;
			} else {
				(startRow, startCol, includeStart) = (0, forward ? -1 : 0, false);
			}
		}

		SearchResultHint = L.Get("Search_Searching");
		SearchHasNoMatch = false;
		SearchHit? hit;
		try {
			hit = await Task.Run(() => TableSearch.FindNext(model.Data, query, matchCase, colMap, rowMap, startRow, startCol, forward, includeStart, cts.Token), cts.Token);
		} catch (OperationCanceledException) {
			return;
		}
		if (cts.IsCancellationRequested || !ReferenceEquals(model, TableModel) || _disposed) {
			return;
		}

		if (hit is not SearchHit h) {
			_lastHit = null;
			model.SetSearchHighlight(query, matchCase, null, null);
			SearchResultHint = L.Get("Search_NoMatch");
			SearchHasNoMatch = true;
			return;
		}

		_lastHit = h;
		int dataRow = model.MapViewRowToData(h.ViewRow);
		int dataCol = colMap[h.MapIndex];
		model.SetSearchHighlight(query, matchCase, dataRow, dataCol);
		(int modelRow, int modelCol) = model.MapViewToModel(h.ViewRow, h.MapIndex);
		model.SelectCell(modelRow, modelCol);
		model.BringIntoView(new SimpleCellAddress(modelCol, modelRow));
		SearchResultHint = L.Format("Search_Position", dataRow + 1, dataCol + 1);

		try {
			SearchCountResult count = await Task.Run(() => TableSearch.Count(model.Data, query, matchCase, colMap, rowMap, h.ViewRow, h.MapIndex, cts.Token), cts.Token);
			if (!cts.IsCancellationRequested && ReferenceEquals(model, TableModel)) {
				SearchResultHint = count.Ordinal > 0
					? L.Format("Search_HitOfTotal", count.Ordinal, count.Total)
					: L.Format("Search_TotalOnly", count.Total);
			}
		} catch (OperationCanceledException) {
		}
	}

	#endregion

	#region 排序 / 过滤

	public void OpenFilter() {
		IsFilterOpen = true;
		RequestFocusFilterBox?.Invoke();
	}

	public void CloseFilter() {
		IsFilterOpen = false;
		RequestFocusGrid?.Invoke();
	}

	private void RebuildFilterColumnOptions() {
		int? selected = SelectedFilterColumn?.DataColumn;
		FilterColumnOptions.Clear();
		FilterColumnOptions.Add(new FilterColumnOption(null, L.Get("Filter_AllColumns")));
		if (TableModel is { } model) {
			foreach (int dataCol in model.CurrentColumnMap) {
				FilterColumnOptions.Add(new FilterColumnOption(dataCol, model.Data.GetColumnName(dataCol)));
			}
		}
		SetProperty(() => SelectedFilterColumn, FilterColumnOptions.FirstOrDefault(o => o.DataColumn == selected) ?? FilterColumnOptions[0]);
	}

	public void RequestSort(int dataColumn, bool? ascending) {
		if (ascending is null) {
			_sortColumn = null;
		} else {
			_sortColumn = dataColumn;
			_sortAscending = ascending.Value;
		}
		_ = ApplyRowTransformAsync();
	}

	public void RequestFilterByValue(int dataColumn, string value) {
		RebuildFilterColumnOptions();
		SetProperty(() => SelectedFilterColumn, FilterColumnOptions.FirstOrDefault(o => o.DataColumn == dataColumn) ?? FilterColumnOptions[0]);
		SetProperty(() => FilterMode, RowFilterMode.Equals);
		IsFilterOpen = true;
		FilterText = value;
	}

	public void RequestClearFilter() {
		_sortColumn = null;
		SetProperty(() => FilterText, string.Empty);
		_ = ApplyRowTransformAsync();
	}

	/// <summary>
	/// 后台多核过滤 + 排序，结果一次性替换为行映射（不复制任何数据）。
	/// </summary>
	private async Task ApplyRowTransformAsync() {
		TableModel? model = TableModel;
		if (model is null) {
			return;
		}
		_rowTransformCts?.Cancel();

		string filterText = FilterText ?? string.Empty;
		bool filterActive = filterText.Length > 0;
		int? sortColumn = _sortColumn;
		bool ascending = _sortAscending;

		if (!filterActive && sortColumn is null) {
			if (model.RowMap is not null || model.SortDataColumn is not null) {
				model.SetRowMap(null, null, true, false);
			}
			FilterResultHint = string.Empty;
			RaisePropertyChanged(nameof(HasActiveFilter));
			UpdateCellDetail();
			return;
		}
		if (!CanSortOrFilter) {
			FilterResultHint = L.Get("Filter_WaitLoading");
			return;
		}

		CancellationTokenSource cts = new();
		_rowTransformCts = cts;
		RowFilterMode mode = FilterMode;
		bool matchCase = FilterMatchCase;
		int[] columns = SelectedFilterColumn?.DataColumn is int dc ? [dc] : [.. model.CurrentColumnMap];
		ITableData data = model.Data;

		IsBusy = true;
		BusyText = sortColumn is null ? L.Get("Busy_Filtering") : L.Get("Busy_Sorting");
		try {
			int[]? rows = await Task.Run(() => {
				int[]? filtered = filterActive ? TableSearch.Filter(data, filterText, mode, matchCase, columns, null, cts.Token) : null;
				return sortColumn is int sc ? TableSearch.Sort(data, sc, ascending, filtered, cts.Token) : filtered;
			}, cts.Token);
			if (cts.IsCancellationRequested || !ReferenceEquals(model, TableModel)) {
				return;
			}
			model.SetRowMap(rows, sortColumn, ascending, filterActive);
			_lastHit = null;
			FilterResultHint = filterActive ? L.Format("Filter_Result", model.ViewRowCount, data.RowCount) : string.Empty;
			RaisePropertyChanged(nameof(HasActiveFilter));
			UpdateCellDetail();
		} catch (OperationCanceledException) {
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(TabItemViewModel));
			FilterResultHint = ex.Message;
		} finally {
			if (ReferenceEquals(_rowTransformCts, cts)) {
				IsBusy = false;
			}
		}
	}

	#endregion

	#region 跳转 / 复制 / 导出

	public event Action? RequestFocusGoToBox;

	public bool IsGoToOpen {
		get => GetProperty(() => IsGoToOpen);
		set {
			if (SetProperty(() => IsGoToOpen, value)) {
				GoToHasError = false;
				if (value) {
					RequestFocusGoToBox?.Invoke();
				} else {
					RequestFocusGrid?.Invoke();
				}
			}
		}
	}

	public string GoToInput {
		get => GetProperty(() => GoToInput);
		set {
			if (SetProperty(() => GoToInput, value)) {
				GoToHasError = false;
			}
		}
	}

	public bool GoToHasError {
		get => GetProperty(() => GoToHasError);
		private set => SetProperty(() => GoToHasError, value);
	}

	public void OpenGoTo() {
		IsGoToOpen = true;
		RequestFocusGoToBox?.Invoke();
	}

	public void ConfirmGoTo() {
		if (GoTo(GoToInput ?? string.Empty)) {
			IsGoToOpen = false;
		} else {
			GoToHasError = true;
		}
	}

	/// <summary>
	/// 跳转：支持 "1200"（行）、"C1200"（Excel 列字母 + 行）、"1200:5" / "R1200C5"（行 + 列序号）。
	/// </summary>
	public bool GoTo(string input) {
		TableModel? model = TableModel;
		if (model is null || string.IsNullOrWhiteSpace(input)) {
			return false;
		}
		if (!TryParseGoTo(input.Trim(), out int dataRow, out int? dataCol)) {
			return false;
		}
		int viewRow = model.MapDataRowToView(Math.Clamp(dataRow, 0, Math.Max(0, model.Data.RowCount - 1)));
		if (viewRow < 0) {
			return false;
		}
		int mapIndex = dataCol is int c ? model.IndexOfDataColumn(c) : 0;
		if (mapIndex < 0) {
			mapIndex = 0;
		}
		(int modelRow, int modelCol) = model.MapViewToModel(viewRow, mapIndex);
		model.SelectCell(modelRow, modelCol);
		model.BringIntoView(new SimpleCellAddress(modelCol, modelRow));
		RequestFocusGrid?.Invoke();
		return true;
	}

	internal static bool TryParseGoTo(string input, out int dataRow, out int? dataCol) {
		dataRow = 0;
		dataCol = null;
		string s = input.Replace(" ", string.Empty);
		if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int row)) {
			dataRow = row - 1;
			return row >= 1;
		}
		string[] parts = s.Split(':', ',');
		if (parts.Length == 2 && int.TryParse(parts[0], out int r2) && int.TryParse(parts[1], out int c2)) {
			dataRow = r2 - 1;
			dataCol = c2 - 1;
			return r2 >= 1 && c2 >= 1;
		}
		string upper = s.ToUpperInvariant();
		if (upper.StartsWith('R') && upper.Contains('C')) {
			int ci = upper.IndexOf('C');
			if (int.TryParse(upper[1..ci], out int r3) && int.TryParse(upper[(ci + 1)..], out int c3)) {
				dataRow = r3 - 1;
				dataCol = c3 - 1;
				return r3 >= 1 && c3 >= 1;
			}
		}
		int letters = 0;
		while (letters < upper.Length && upper[letters] is >= 'A' and <= 'Z') {
			letters++;
		}
		if (letters is > 0 and <= 3 && int.TryParse(upper[letters..], out int r4)) {
			int col = 0;
			for (int i = 0; i < letters; i++) {
				col = (col * 26) + (upper[i] - 'A' + 1);
			}
			dataRow = r4 - 1;
			dataCol = col - 1;
			return r4 >= 1;
		}
		return false;
	}

	public void RequestCopy(CopyFormat format, bool includeHeaders) {
		TableModel? model = TableModel;
		SelectionRect? rect = model?.SelectionRect;
		if (model is null || rect is null) {
			return;
		}
		try {
			TableTextExporter.BuildSelectionText(model, rect, format, includeHeaders).CopyToClipboard();
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(TabItemViewModel));
		}
	}

	public async Task ExportViewAsync(string targetPath) {
		TableModel? model = TableModel;
		if (model is null) {
			return;
		}
		int[] colMap = [.. model.CurrentColumnMap];
		IReadOnlyList<int>? rowMap = model.RowMap;
		ITableData data = model.Data;
		IsBusy = true;
		BusyText = L.Get("Busy_Exporting");
		Progress<double> progress = new(p => BusyText = L.Format("Busy_ExportingProgress", p));
		try {
			await Task.Run(() => TableTextExporter.ExportViewToCsv(data, colMap, rowMap, targetPath, progress, CancellationToken.None));
		} finally {
			IsBusy = false;
		}
	}

	public void RequestShowCellDetail() => IsDetailOpen = true;

	#endregion

	#region 选区统计 / 详情

	private void ObserveModel(TableModel? model) {
		if (_observedModel is not null) {
			_observedModel.PropertyChanged -= OnModelPropertyChanged;
			_observedModel.CurrentCellChanged -= OnModelCurrentCellChanged;
		}
		_observedModel = model;
		if (model is not null) {
			model.PropertyChanged += OnModelPropertyChanged;
			model.CurrentCellChanged += OnModelCurrentCellChanged;
		}
		SelectionStatsText = string.Empty;
		UpdateCellDetail();
	}

	private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e) {
		if (e.PropertyName == nameof(TableModel.SelectionRect)) {
			_selectionStatsDebounce.Stop();
			_selectionStatsDebounce.Start();
		} else if (e.PropertyName == nameof(TableModel.IsFiltered)) {
			RaisePropertyChanged(nameof(HasActiveFilter));
		}
	}

	private void OnModelCurrentCellChanged() {
		if (IsDetailOpen) {
			UpdateCellDetail();
		}
	}

	private async Task UpdateSelectionStatsAsync() {
		_statsCts?.Cancel();
		TableModel? model = TableModel;
		SelectionRect? rect = model?.SelectionRect;
		if (model is null || rect is null || rect.GetCellsCount() <= 1) {
			SelectionStatsText = string.Empty;
			return;
		}

		CancellationTokenSource cts = new();
		_statsCts = cts;
		int rowFrom = Math.Min(rect.RectFrom.Row, rect.RectTo.Row);
		int rowTo = Math.Max(rect.RectFrom.Row, rect.RectTo.Row);
		int colFrom = Math.Min(rect.RectFrom.Column, rect.RectTo.Column);
		int colTo = Math.Max(rect.RectFrom.Column, rect.RectTo.Column);

		try {
			(long count, long numeric, double sum, double min, double max) = await Task.Run(() => {
				long cnt = 0;
				long num = 0;
				double s = 0;
				double mn = double.MaxValue;
				double mx = double.MinValue;
				for (int r = rowFrom; r <= rowTo; r++) {
					if ((r & 1023) == 0) {
						cts.Token.ThrowIfCancellationRequested();
					}
					for (int c = colFrom; c <= colTo; c++) {
						(int dataRow, int dataCol) = model.MapModelToDataAddress(r, c);
						if (model.Data.TryGetCellNumber(dataRow, dataCol, out double v)) {
							cnt++;
							num++;
							s += v;
							mn = Math.Min(mn, v);
							mx = Math.Max(mx, v);
						} else if (model.Data.GetCellText(dataRow, dataCol).Length > 0) {
							cnt++;
						}
					}
				}
				return (cnt, num, s, mn, mx);
			}, cts.Token);

			if (cts.IsCancellationRequested) {
				return;
			}
			SelectionStatsText = numeric > 0
				? L.Format("Stats_Full", count, sum, sum / numeric, min, max)
				: L.Format("Stats_CountOnly", count);
		} catch (OperationCanceledException) {
		}
	}

	private void UpdateCellDetail() {
		if (!IsDetailOpen) {
			return;
		}
		TableModel? model = TableModel;
		FastGridCellAddress cur = model?.CurrentSelectedCell ?? FastGridCellAddress.Empty;
		if (model is null || !cur.IsCell) {
			DetailTitle = string.Empty;
			DetailText = string.Empty;
			DetailIsJson = false;
			return;
		}

		(int dataRow, int dataCol) = model.MapModelToDataAddress(cur.Row!.Value, cur.Column!.Value);
		string text = model.Data.GetCellText(dataRow, dataCol);
		DetailTitle = L.Format("Detail_Title", model.Data.GetColumnName(dataCol), dataRow + 1, dataCol + 1);

		string trimmed = text.TrimStart();
		DetailIsJson = false;
		if (trimmed.Length > 1 && (trimmed[0] == '{' || trimmed[0] == '[')) {
			try {
				using JsonDocument doc = JsonDocument.Parse(text);
				DetailIsJson = true;
				if (DetailFormatJson) {
					text = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions {
						WriteIndented = true,
						Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
					});
				}
			} catch (JsonException) {
			}
		}
		DetailText = text;
	}

	#endregion

	public static string FormatEncodingOption(Encoding encoding) => Models.TextEncodingDetector.GetDisplayName(encoding);

	public void Dispose() {
		if (_disposed) {
			return;
		}
		_disposed = true;

		_regexConfigService.RegexConfigChanged -= OnRegexConfigChanged;
		LocalizationManager.Instance.LanguageChanged -= OnLanguageChanged;
		_fileChangeDebounce.Stop();
		_selectionStatsDebounce.Stop();
		if (_watcher is not null) {
			_watcher.EnableRaisingEvents = false;
			_watcher.Dispose();
		}
		_openCts?.Cancel();
		_openCts?.Dispose();
		_openCts = null;

		ObserveModel(null);
		ReleaseCurrentBook();
		Disposed?.Invoke();
	}
}
