using System.Text;

namespace SimpleExcelViewer.Interfaces;

/// <summary>
/// 单张只读表的流式数据契约。后台加载期间 RowCount / ColumnCount 可持续增长，并通过 RowsChanged 通知（已在加载器侧按时间节流）。
/// </summary>
public interface ITableData : IDisposable {
	string SheetName { get; }
	int RowCount { get; }
	int ColumnCount { get; }
	bool IsLoading { get; }
	bool IsCompleted { get; }

	event Action? RowsChanged;

	string GetColumnName(int index);
	string GetCellText(int row, int column);

	/// <summary>
	/// 零分配读取数值（排序、选区统计使用）。默认实现走文本宽松解析。
	/// </summary>
	bool TryGetCellNumber(int row, int column, out double value) {
		return Models.CellValueParser.TryParseNumber(GetCellText(row, column), out value);
	}

	/// <summary>
	/// 可选的整行预筛器：返回 false 的行保证不包含关键词（零漏检），用于搜索 / 过滤跳过绝大多数行的逐格解码。
	/// </summary>
	Func<int, bool>? CreateRowPrefilter(string query, bool matchCase) => null;
}

/// <summary>
/// 打开文件时的手动覆盖选项（重新打开为指定编码 / 分隔符 / 首行是否为表头）。
/// </summary>
public sealed record TableOpenOptions {
	public static TableOpenOptions Default { get; } = new();

	public Encoding? Encoding { get; init; }
	public char? Delimiter { get; init; }
	public bool HasHeaderRow { get; init; } = true;

	public bool IsDefault => Encoding is null && Delimiter is null && HasHeaderRow;
}

public enum TableLoadStage {
	Idle,
	Indexing,
	LoadingSheets,
	Completed,
	Interrupted,
	Failed,
}

/// <summary>
/// 结构化的后台加载状态，由界面层按当前语言格式化显示（加载器本身不拼接任何界面文案）。
/// </summary>
public readonly record struct TableLoadStatus(
	TableLoadStage Stage,
	long Rows = 0,
	double? Progress = null,
	double MegabytesPerSecond = 0,
	long ElapsedMilliseconds = 0,
	int SheetCount = 0,
	int CompletedSheets = 0,
	string? ErrorMessage = null
) {
	public static TableLoadStatus Idle { get; } = new(TableLoadStage.Idle);
}

public enum TableFileKind {
	Delimited,
	Excel,
	JsonLines,
}

public enum TailAppendResult {
	NoChange,
	Appended,
	NeedsReload,
}

public interface ITableBook : IDisposable {
	string FilePath { get; }
	TableFileKind Kind { get; }
	string FormatName { get; }
	string EncodingName { get; }
	string DelimiterName { get; }
	TableOpenOptions Options { get; }
	Encoding? DetectedEncoding { get; }
	char? DetectedDelimiter { get; }
	IReadOnlyList<ITableData> Sheets { get; }
	bool IsBackgroundLoading { get; }
	bool IsInterrupted { get; }
	TableLoadStatus Status { get; }

	/// <summary>是否支持尾随模式下的增量追加（仅非转码的分隔符文本支持，其余返回 NeedsReload）。</summary>
	bool SupportsTailAppend { get; }

	event Action? StatusChanged;

	void InterruptLoading();
	void PrioritizeSheet(int sheetIndex);

	Task<TailAppendResult> TryAppendNewDataAsync(CancellationToken token);
}
