using SimpleExcelViewer.Interfaces;
using System.Text;

namespace SimpleExcelViewer.Models;

/// <summary>
/// 所有格式共用的工作簿外壳：持有各工作表、后台加载取消令牌与结构化加载状态。
/// </summary>
public sealed class LoadedTableBook : ITableBook {
	private readonly CancellationTokenSource _cts;
	private readonly Action<int>? _prioritizeSheetCallback;
	private volatile bool _isBackgroundLoading;
	private volatile bool _isInterrupted;
	private TableLoadStatus _status = TableLoadStatus.Idle;

	public string FilePath { get; }
	public TableFileKind Kind { get; }
	public string FormatName { get; }
	public string EncodingName { get; init; } = string.Empty;
	public string DelimiterName { get; init; } = string.Empty;
	public TableOpenOptions Options { get; }
	public Encoding? DetectedEncoding { get; init; }
	public char? DetectedDelimiter { get; init; }
	public IReadOnlyList<ITableData> Sheets { get; }

	public bool IsBackgroundLoading => _isBackgroundLoading;
	public bool IsInterrupted => _isInterrupted;
	public TableLoadStatus Status => _status;

	/// <summary>尾随追加处理器（由具体加载器注入），为 null 表示不支持增量追加。</summary>
	internal Func<CancellationToken, Task<TailAppendResult>>? TailAppendHandler { get; set; }
	public bool SupportsTailAppend => TailAppendHandler is not null;

	private readonly CancellationToken _token;
	public CancellationToken Token => _token;

	public event Action? StatusChanged;

	public LoadedTableBook(
		string filePath,
		TableFileKind kind,
		string formatName,
		TableOpenOptions options,
		IReadOnlyList<ITableData> sheets,
		bool hasBackgroundWork,
		CancellationToken externalToken,
		Action<int>? prioritizeSheetCallback = null
	) {
		FilePath = filePath;
		Kind = kind;
		FormatName = formatName;
		Options = options;
		Sheets = sheets;
		_isBackgroundLoading = hasBackgroundWork;
		_prioritizeSheetCallback = prioritizeSheetCallback;
		_cts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
		_token = _cts.Token;
		if (!hasBackgroundWork) {
			long rows = 0;
			foreach (ITableData sheet in sheets) {
				rows += sheet.RowCount;
			}
			_status = new TableLoadStatus(TableLoadStage.Completed, rows, 1.0, SheetCount: sheets.Count, CompletedSheets: sheets.Count);
		}
	}

	internal void UpdateStatus(TableLoadStatus status) {
		_status = status;
		_isBackgroundLoading = status.Stage is TableLoadStage.Indexing or TableLoadStage.LoadingSheets;
		StatusChanged?.Invoke();
	}

	public void InterruptLoading() {
		if (!_isBackgroundLoading) {
			return;
		}
		_isInterrupted = true;
		try {
			_cts.Cancel();
		} catch (ObjectDisposedException) {
		}
		long rows = 0;
		foreach (ITableData sheet in Sheets) {
			rows += sheet.RowCount;
		}
		UpdateStatus(new TableLoadStatus(TableLoadStage.Interrupted, rows, SheetCount: Sheets.Count));
	}

	public void PrioritizeSheet(int sheetIndex) {
		_prioritizeSheetCallback?.Invoke(sheetIndex);
	}

	public Task<TailAppendResult> TryAppendNewDataAsync(CancellationToken token) {
		Func<CancellationToken, Task<TailAppendResult>>? handler = TailAppendHandler;
		if (handler is null || _isBackgroundLoading) {
			return Task.FromResult(handler is null ? TailAppendResult.NeedsReload : TailAppendResult.NoChange);
		}
		return handler(token);
	}

	public void Dispose() {
		try {
			_cts.Cancel();
		} catch (ObjectDisposedException) {
		}
		_cts.Dispose();
		foreach (ITableData sheet in Sheets) {
			sheet.Dispose();
		}
	}
}
