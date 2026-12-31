using FastWpfGrid;
using RW.Common.Helpers;
using RW.Common.WPF.Helpers;
using RW.Common.WPF.Models;
using RW.Icons;
using SimpleExcelViewer.Enums;
using SimpleExcelViewer.Interfaces;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.Services;
using SimpleExcelViewer.ViewModelServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace SimpleExcelViewer.Models;

public enum CopyFormat {
	Tsv,
	Csv,
	Markdown,
	Json,
	SqlInsert,
}

/// <summary>
/// 表格模型的宿主（标签页 ViewModel）：右键菜单中的排序、过滤、复制、详情等操作委托给宿主异步执行。
/// </summary>
public interface ITableModelHost {
	bool CanSortOrFilter { get; }
	bool HasActiveFilter { get; }
	void RequestSort(int dataColumn, bool? ascending);
	void RequestFilterByValue(int dataColumn, string value);
	void RequestClearFilter();
	void RequestCopy(CopyFormat format, bool includeHeaders);
	void RequestShowCellDetail();
}

/// <summary>
/// FastWpfGrid 数据模型：负责逻辑列映射（隐藏 / 重排）、行映射（排序 / 过滤）、转置、搜索高亮、正则染色与列对齐推断。
/// 渲染热路径（GetCell）只做数组下标映射与单次 GetCellText，不分配任何集合。
/// </summary>
public class TableModel : FastGridModelBase, IDisposable {
	private const int AlignmentSampleRows = 200;

	public ITableData Data { get; }
	public ITableModelHost? Host { get; set; }

	private List<int> _visibleColumnMap = [];
	private int _knownDataColumnCount;
	private int[]? _rowMap;
	private int[]? _inverseRowMap;
	private byte[] _inferredAlignment = [];
	private byte[] _effectiveAlignmentCache = [];
	private readonly Dictionary<int, ColumnTextAlignment> _alignmentOverrides = [];

	private bool isTransposed;
	private ColumnHeaderType columnHeaderType;
	private bool _disposed;

	private string? _searchQuery;
	private bool _searchMatchCase;
	private int? _matchDataRow;
	private int? _matchDataCol;

	private readonly List<CompiledRegexItem> _compiledRegexes = [];

	private sealed record CompiledRegexItem(Regex Pattern, Color? BackgroundColor, Color? ForegroundColor);

	public IReadOnlyList<int> CurrentColumnMap => _visibleColumnMap;
	public IReadOnlyList<int>? RowMap => _rowMap;
	public int? SortDataColumn { get; private set; }
	public bool SortAscending { get; private set; } = true;
	public bool IsFiltered { get; private set; }

	public override bool EnableDragReorderColumn => !isTransposed;

	public bool IsTransposed {
		get => isTransposed;
		set {
			if (isTransposed != value) {
				FastGridCellAddress prevCell = CurrentSelectedCell;
				isTransposed = value;
				SetColumnArrange(hidden: [], frozen: []);
				SetRowArrange(hidden: [], frozen: []);
				Layout.ColumnWidths.Clear();
				RefreshDimensions();
				if (prevCell.IsCell) {
					int nextRow = prevCell.Column!.Value;
					int nextCol = prevCell.Row!.Value;
					if (nextRow >= 0 && nextRow < RowCount && nextCol >= 0 && nextCol < ColumnCount) {
						SelectCell(nextRow, nextCol);
					}
				}
				InvalidateAll();
			}
		}
	}

	public ColumnHeaderType ColumnHeaderType {
		get => columnHeaderType;
		set {
			if (columnHeaderType != value) {
				columnHeaderType = value;
				InvalidateAll();
			}
		}
	}

	/// <summary>视图行数（过滤后）。</summary>
	public int ViewRowCount => _rowMap?.Length ?? Data.RowCount;

	public TableModel(ITableData data) : base(data.ColumnCount, data.RowCount) {
		Data = data;
		ResetColumns();
		Data.RowsChanged += OnDataRowsChanged;
	}

	private void OnDataRowsChanged() {
		if (_disposed) {
			return;
		}
		Dispatcher? dispatcher = Application.Current?.Dispatcher;
		if (dispatcher is null) {
			return;
		}
		if (dispatcher.CheckAccess()) {
			RefreshDimensions();
		} else {
			_ = dispatcher.BeginInvoke(DispatcherPriority.Background, () => {
				if (!_disposed) {
					RefreshDimensions();
				}
			});
		}
	}

	public void RefreshDimensions() {
		int dataColumns = Data.ColumnCount;
		if (dataColumns > _knownDataColumnCount) {
			// 后续数据出现更多列（CSV 超宽行 / JSONL 新键）：自动追加到可见列末尾
			for (int c = _knownDataColumnCount; c < dataColumns; c++) {
				_visibleColumnMap.Add(c);
			}
			_knownDataColumnCount = dataColumns;
		}

		int visibleDataColumnCount = _visibleColumnMap.Count;
		int viewRows = ViewRowCount;
		if (IsTransposed) {
			UpdateColumnAndRowCount(viewRows, visibleDataColumnCount, recountColumnWidths: false);
		} else {
			UpdateColumnAndRowCount(visibleDataColumnCount, viewRows, recountColumnWidths: false);
		}
		RaisePropertyChanged(nameof(ViewRowCountDisplay));
		RaisePropertyChanged(nameof(ColumnCountDisplay));
	}

	/// <summary>状态栏显示用的千分位行数（过滤时显示“可见 / 总数”）。</summary>
	public string ViewRowCountDisplay => _rowMap is null
		? Data.RowCount.ToString("N0")
		: $"{_rowMap.Length:N0} / {Data.RowCount:N0}";

	public string ColumnCountDisplay => _visibleColumnMap.Count == Data.ColumnCount
		? Data.ColumnCount.ToString("N0")
		: $"{_visibleColumnMap.Count:N0} / {Data.ColumnCount:N0}";

	public void ResetColumns() {
		_alignmentOverrides.Clear();
		_effectiveAlignmentCache = [];
		_knownDataColumnCount = Data.ColumnCount;
		_visibleColumnMap = [.. Enumerable.Range(0, _knownDataColumnCount)];
		SetColumnArrange(hidden: [], frozen: []);
		SetRowArrange(hidden: [], frozen: []);
		Layout.ColumnWidths.Clear();
		RefreshDimensions();
		AutoColumnWidth();
		InvalidateAll();
	}

	public void UpdateColumns(IEnumerable<int>? orderedVisibleIndices) {
		if (orderedVisibleIndices is null) {
			return;
		}
		ApplyColumnConfiguration([.. orderedVisibleIndices], null, replaceAlignments: false, autoFitWidths: true);
	}

	public void ApplyColumnConfiguration(
		IReadOnlyList<int>? orderedVisibleIndices,
		IReadOnlyDictionary<int, ColumnTextAlignment>? alignmentOverrides,
		bool replaceAlignments = true,
		bool autoFitWidths = true
	) {
		if (replaceAlignments) {
			_alignmentOverrides.Clear();
			if (alignmentOverrides is not null) {
				foreach (KeyValuePair<int, ColumnTextAlignment> kv in alignmentOverrides) {
					if (kv.Key >= 0 && kv.Key < Data.ColumnCount) {
						_alignmentOverrides[kv.Key] = kv.Value;
					}
				}
			}
			_effectiveAlignmentCache = [];
		} else if (alignmentOverrides is { Count: > 0 }) {
			foreach (KeyValuePair<int, ColumnTextAlignment> kv in alignmentOverrides) {
				if (kv.Key >= 0 && kv.Key < Data.ColumnCount) {
					_alignmentOverrides[kv.Key] = kv.Value;
				}
			}
			_effectiveAlignmentCache = [];
		}

		bool columnsChanged = false;
		if (orderedVisibleIndices is not null) {
			List<int> valid = new(orderedVisibleIndices.Count);
			HashSet<int> seen = [];
			for (int i = 0; i < orderedVisibleIndices.Count; i++) {
				int idx = orderedVisibleIndices[i];
				if (idx >= 0 && idx < Data.ColumnCount && seen.Add(idx)) {
					valid.Add(idx);
				}
			}
			if (valid.Count > 0 && !_visibleColumnMap.SequenceEqual(valid)) {
				_visibleColumnMap = valid;
				columnsChanged = true;
			}
		}

		if (columnsChanged) {
			SetColumnArrange(hidden: [], frozen: []);
			Layout.ColumnWidths.Clear();
			RefreshDimensions();
			if (autoFitWidths) {
				AutoColumnWidth();
			}
		}
		InvalidateAll();
	}

	public bool HasColumnAlignmentOverride(int dataCol) => _alignmentOverrides.ContainsKey(dataCol);

	public IReadOnlyDictionary<int, ColumnTextAlignment> AlignmentOverrides => _alignmentOverrides;

	public void SetColumnAlignment(IEnumerable<int> dataColumns, ColumnTextAlignment? alignment) {
		bool changed = false;
		foreach (int col in dataColumns) {
			if (col < 0 || col >= Data.ColumnCount) {
				continue;
			}
			if (alignment is ColumnTextAlignment target) {
				if (!_alignmentOverrides.TryGetValue(col, out ColumnTextAlignment existing) || existing != target) {
					_alignmentOverrides[col] = target;
					changed = true;
				}
			} else if (_alignmentOverrides.Remove(col)) {
				changed = true;
			}
		}

		if (changed) {
			_effectiveAlignmentCache = [];
			InvalidateAll();
		}
	}

	public List<int>? CaptureVisibleColumnsForSession() {
		int total = Data.ColumnCount;
		if (_visibleColumnMap.Count == total) {
			bool isDefault = true;
			for (int i = 0; i < total; i++) {
				if (_visibleColumnMap[i] != i) {
					isDefault = false;
					break;
				}
			}
			if (isDefault) {
				return null;
			}
		}
		return [.. _visibleColumnMap];
	}

	public Dictionary<int, ColumnTextAlignment>? CaptureColumnAlignmentsForSession() {
		return _alignmentOverrides.Count == 0 ? null : new Dictionary<int, ColumnTextAlignment>(_alignmentOverrides);
	}

	/// <summary>
	/// 应用排序 / 过滤后的行映射（null 恢复原始顺序）。
	/// </summary>
	public void SetRowMap(int[]? rowMap, int? sortDataColumn, bool sortAscending, bool isFiltered) {
		_rowMap = rowMap;
		_inverseRowMap = null;
		SortDataColumn = sortDataColumn;
		SortAscending = sortAscending;
		IsFiltered = isFiltered;
		SetRowArrange(hidden: [], frozen: []);
		RefreshDimensions();
		InvalidateAll();
		RaisePropertyChanged(nameof(IsFiltered));
		RaisePropertyChanged(nameof(SortDataColumn));
	}

	public override void OnColumnReorder(int startIndex, int targetIndex) {
		if (isTransposed || startIndex < 0 || startIndex >= _visibleColumnMap.Count) {
			return;
		}

		int clampedTarget = Math.Clamp(targetIndex, 0, _visibleColumnMap.Count);
		if (clampedTarget == startIndex || clampedTarget == startIndex + 1) {
			return;
		}

		int movedDataCol = _visibleColumnMap[startIndex];
		_visibleColumnMap.RemoveAt(startIndex);
		if (clampedTarget > startIndex) {
			clampedTarget--;
		}
		_visibleColumnMap.Insert(clampedTarget, movedDataCol);

		Layout.ColumnWidths.Clear();
		RefreshDimensions();
		AutoColumnWidth();
		InvalidateAll();
	}

	public void SetSearchHighlight(string? query, bool matchCase, int? matchDataRow, int? matchDataCol) {
		_searchQuery = string.IsNullOrEmpty(query) ? null : query;
		_searchMatchCase = matchCase;
		_matchDataRow = matchDataRow;
		_matchDataCol = matchDataCol;
		InvalidateAll();
	}

	/// <summary>视图行 → 数据行。</summary>
	public int MapViewRowToData(int viewRow) {
		int[]? map = _rowMap;
		if (map is null) {
			return viewRow;
		}
		return (uint)viewRow < (uint)map.Length ? map[viewRow] : -1;
	}

	/// <summary>数据行 → 视图行（被过滤掉时返回 -1）。</summary>
	public int MapDataRowToView(int dataRow) {
		int[]? map = _rowMap;
		if (map is null) {
			return (uint)dataRow < (uint)Data.RowCount ? dataRow : -1;
		}
		int[]? inverse = _inverseRowMap;
		if (inverse is null) {
			inverse = new int[Data.RowCount];
			Array.Fill(inverse, -1);
			for (int i = 0; i < map.Length; i++) {
				if ((uint)map[i] < (uint)inverse.Length) {
					inverse[map[i]] = i;
				}
			}
			_inverseRowMap = inverse;
		}
		return (uint)dataRow < (uint)inverse.Length ? inverse[dataRow] : -1;
	}

	/// <summary>视图坐标（行、可见列下标）→ 模型（网格）坐标。</summary>
	public (int ModelRow, int ModelCol) MapViewToModel(int viewRow, int mapIndex) {
		return isTransposed ? (mapIndex, viewRow) : (viewRow, mapIndex);
	}

	/// <summary>模型（网格）坐标 → 视图坐标（行、可见列下标）。</summary>
	public (int ViewRow, int MapIndex) MapModelToView(int modelRow, int modelCol) {
		return isTransposed ? (modelCol, modelRow) : (modelRow, modelCol);
	}

	public (int DataRow, int DataCol) MapModelToDataAddress(int modelRow, int modelCol) {
		(int viewRow, int mapIndex) = MapModelToView(modelRow, modelCol);
		int dCol = (uint)mapIndex < (uint)_visibleColumnMap.Count ? _visibleColumnMap[mapIndex] : 0;
		int dRow = Math.Max(0, MapViewRowToData(Math.Max(0, viewRow)));
		return (dRow, dCol);
	}

	public int IndexOfDataColumn(int dataCol) => _visibleColumnMap.IndexOf(dataCol);

	public SelectionRect? SelectionRect {
		get => GetValue<SelectionRect?>();
		set => SetValue(value);
	}

	public override void SelectionChanged(SelectionRect? selectionRect) {
		base.SelectionChanged(selectionRect);
		SelectionRect = selectionRect;
	}

	/// <summary>当前单元格变化（单元格详情面板据此刷新）。</summary>
	public event Action? CurrentCellChanged;

	public override void OnSelectedCellChanged(FastGridCellAddress current) {
		base.OnSelectedCellChanged(current);
		CurrentCellChanged?.Invoke();
	}

	/// <summary>不带表头格式修饰的原始列名（复制 / 导出使用）。</summary>
	public string GetPlainColumnName(int dataCol) => Data.GetColumnName(dataCol);

	public override string GetColumnHeaderText(int column) {
		if (IsTransposed) {
			int dataRow = MapViewRowToData(column);
			return L.Format("Grid_RowHeader", dataRow + 1);
		}
		if ((uint)column >= (uint)_visibleColumnMap.Count) {
			return string.Empty;
		}
		int dataCol = _visibleColumnMap[column];
		string text = FormatColumnName(dataCol);
		if (SortDataColumn == dataCol) {
			text += SortAscending ? "  ▲" : "  ▼";
		}
		return text;
	}

	public override string GetRowHeaderText(int row) {
		if (IsTransposed) {
			if ((uint)row >= (uint)_visibleColumnMap.Count) {
				return string.Empty;
			}
			int dataCol = _visibleColumnMap[row];
			string text = FormatColumnName(dataCol);
			return SortDataColumn == dataCol ? text + (SortAscending ? "  ▲" : "  ▼") : text;
		}
		// 排序 / 过滤后仍显示原始数据行号，便于溯源
		return (MapViewRowToData(row) + 1).ToString();
	}

	private string FormatColumnName(int dataColIndex) {
		string name = Data.GetColumnName(dataColIndex);
		return ColumnHeaderType switch {
			ColumnHeaderType.Name_Index => $"{name} ({dataColIndex})",
			ColumnHeaderType.Name_Number => $"{name} ({dataColIndex + 1})",
			ColumnHeaderType.Name_Alphabet => $"{name} ({(dataColIndex + 1).IndexToColumn()})",
			_ => name,
		};
	}

	public override string GetCellText(int row, int column) {
		(int viewRow, int mapIndex) = MapModelToView(row, column);
		if ((uint)mapIndex >= (uint)_visibleColumnMap.Count) {
			return string.Empty;
		}
		int dataRow = MapViewRowToData(viewRow);
		return dataRow < 0 ? string.Empty : Data.GetCellText(dataRow, _visibleColumnMap[mapIndex]);
	}

	public override FastGridCell GetCell(IFastGridView view, int row, int column) {
		int viewRow;
		int mapIndex;
		if (isTransposed) {
			viewRow = column;
			mapIndex = row;
		} else {
			viewRow = row;
			mapIndex = column;
		}
		if ((uint)mapIndex >= (uint)_visibleColumnMap.Count) {
			return FastGridCell.Empty;
		}
		int realDataCol = _visibleColumnMap[mapIndex];
		int realDataRow = MapViewRowToData(viewRow);
		if (realDataRow < 0) {
			return FastGridCell.Empty;
		}

		string cellText = Data.GetCellText(realDataRow, realDataCol);
		RenderTextAlignment alignment = GetColumnAlignment(realDataCol);
		GridPalette palette = ThemeManager.Instance.GridPalette;

		// 1. 当前搜索焦点单元格高亮（最高优先级）
		if (_matchDataRow == realDataRow && _matchDataCol == realDataCol) {
			return FastGridCell.CreateText(cellText, alignment, palette.SearchActiveBg, palette.SearchActiveFg, palette.SearchActiveBorder, isBold: true);
		}

		Color? bgColor = null;
		Color? fgColor = null;

		// 2. 搜索词全局视口高亮
		if (_searchQuery != null && cellText.Length >= _searchQuery.Length
			&& cellText.Contains(_searchQuery, _searchMatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)) {
			bgColor = palette.SearchPassiveBg;
		}

		// 3. 正则表达式条件染色（NonBacktracking / 超时保护，绝不卡死渲染线程）
		if (_compiledRegexes.Count > 0 && cellText.Length > 0) {
			for (int i = 0; i < _compiledRegexes.Count; i++) {
				CompiledRegexItem item = _compiledRegexes[i];
				bool matched;
				try {
					matched = item.Pattern.IsMatch(cellText);
				} catch (RegexMatchTimeoutException) {
					matched = false;
				}
				if (matched) {
					bgColor ??= item.BackgroundColor;
					if (item.ForegroundColor != null) {
						fgColor = item.ForegroundColor;
					}
					break;
				}
			}
		}

		return FastGridCell.CreateText(cellText, alignment, bgColor, fgColor);
	}

	/// <summary>
	/// 列默认对齐推断：采样前 200 行，≥ 80% 非空值为数字的列默认右对齐，其余左对齐。
	/// </summary>
	public ColumnTextAlignment InferDefaultColumnAlignment(int dataCol) {
		byte[] inferred = _inferredAlignment;
		if ((uint)dataCol < (uint)inferred.Length && inferred[dataCol] != 0) {
			return inferred[dataCol] == 2 ? ColumnTextAlignment.Right : ColumnTextAlignment.Left;
		}

		int rows = Math.Min(Data.RowCount, AlignmentSampleRows);
		bool sampleIsFinal = rows >= AlignmentSampleRows || !Data.IsLoading;
		int nonEmpty = 0;
		int numeric = 0;
		for (int r = 0; r < rows; r++) {
			if (Data.TryGetCellNumber(r, dataCol, out _)) {
				numeric++;
				nonEmpty++;
			} else if (Data.GetCellText(r, dataCol).Length > 0) {
				nonEmpty++;
			}
		}
		bool isNumeric = nonEmpty > 0 && numeric >= nonEmpty * 0.8;
		if (sampleIsFinal && dataCol >= 0) {
			if (dataCol >= inferred.Length) {
				Array.Resize(ref inferred, Math.Max(dataCol + 1, Data.ColumnCount));
				_inferredAlignment = inferred;
			}
			inferred[dataCol] = isNumeric ? (byte)2 : (byte)1;
		}
		return isNumeric ? ColumnTextAlignment.Right : ColumnTextAlignment.Left;
	}

	public ColumnTextAlignment GetEffectiveColumnAlignment(int dataCol) {
		if (_alignmentOverrides.TryGetValue(dataCol, out ColumnTextAlignment custom)) {
			return custom;
		}
		return InferDefaultColumnAlignment(dataCol);
	}

	/// <summary>
	/// 渲染热路径 O(1) 列对齐查询（一维紧凑 byte[] 缓存，零字典查找、零堆分配）。
	/// </summary>
	private RenderTextAlignment GetColumnAlignment(int dataCol) {
		byte[] cache = _effectiveAlignmentCache;
		if ((uint)dataCol < (uint)cache.Length) {
			byte cached = cache[dataCol];
			if (cached != 0) {
				return cached switch {
					2 => RenderTextAlignment.Center,
					3 => RenderTextAlignment.Right,
					_ => RenderTextAlignment.Left,
				};
			}
		}

		ColumnTextAlignment effective;
		bool canCache;
		if (_alignmentOverrides.TryGetValue(dataCol, out ColumnTextAlignment custom)) {
			effective = custom;
			canCache = true;
		} else {
			effective = InferDefaultColumnAlignment(dataCol);
			canCache = Data.RowCount >= AlignmentSampleRows || !Data.IsLoading;
		}

		if (canCache && dataCol >= 0) {
			if (dataCol >= cache.Length) {
				Array.Resize(ref cache, Math.Max(dataCol + 1, Data.ColumnCount));
				_effectiveAlignmentCache = cache;
			}
			cache[dataCol] = effective switch {
				ColumnTextAlignment.Center => 2,
				ColumnTextAlignment.Right => 3,
				_ => 1,
			};
		}
		return effective.ToRenderAlignment();
	}

	public override FastGridCell GetColumnHeader(IFastGridView view, int column) {
		FastGridCell cell = FastGridCell.CreateText(GetColumnHeaderText(column), RenderTextAlignment.Center, isBold: true);
		return cell;
	}

	public override IContextMenuCreator? GetContextMenu(IFastGridView grid, SelectionRect? selectionRect, FastGridCellAddress cell) {
		List<ContextMenuModelItem?> items;
		if (cell.IsColumnHeader) {
			items = isTransposed
				? BuildRowAxisContextMenuItems(grid, cell.Column)
				: BuildDataColumnHeaderContextMenuItems(grid, selectionRect, cell.Column);
		} else if (cell.IsRowHeader) {
			items = isTransposed
				? BuildDataColumnHeaderContextMenuItems(grid, selectionRect, cell.Row)
				: BuildRowAxisContextMenuItems(grid, cell.Row);
		} else if (cell.IsGridHeader) {
			items = BuildGridHeaderContextMenuItems(grid);
		} else if (cell.IsCell) {
			items = BuildCellContextMenuItems(grid, selectionRect, cell);
		} else {
			return null;
		}

		if (items.Count == 0) {
			return null;
		}
		ContextMenuModelEx contextMenu = [];
		foreach (ContextMenuModelItem? item in items) {
			contextMenu.Add(item!);
		}
		return contextMenu;
	}

	private static IconView Icon(IconNameEnum icon) => new() { Icon = icon, FontSize = 16 };

	private static ContextMenuModelItem Item(string key, Action action, IconNameEnum? icon = null, string gesture = "", bool enabled = true) {
		return new ContextMenuModelItem(L.Get(key), icon is IconNameEnum i ? Icon(i) : null!, action) {
			InputGestureText = gesture,
			IsEnabled = enabled,
		};
	}

	private ContextMenuModelItem BuildCopyAsMenu(bool hasSelection) {
		List<ContextMenuModelItem> children = [
			Item("Menu_CopyAsCsv", () => Host?.RequestCopy(CopyFormat.Csv, true), enabled: hasSelection),
			Item("Menu_CopyAsMarkdown", () => Host?.RequestCopy(CopyFormat.Markdown, true), enabled: hasSelection),
			Item("Menu_CopyAsJson", () => Host?.RequestCopy(CopyFormat.Json, true), enabled: hasSelection),
			Item("Menu_CopyAsSql", () => Host?.RequestCopy(CopyFormat.SqlInsert, true), enabled: hasSelection),
		];
		return new ContextMenuModelItem(L.Get("Menu_CopyAs"), Icon(IconNameEnum.ClipboardMultiple_Regular), children) {
			IsEnabled = hasSelection,
		};
	}

	private List<ContextMenuModelItem?> BuildSortItems(int dataCol) {
		bool canSort = Host?.CanSortOrFilter == true;
		List<ContextMenuModelItem?> items = [
			Item("Menu_SortAscending", () => Host?.RequestSort(dataCol, true), IconNameEnum.ArrowSortUp_Regular, enabled: canSort),
			Item("Menu_SortDescending", () => Host?.RequestSort(dataCol, false), IconNameEnum.ArrowSortDown_Regular, enabled: canSort),
		];
		if (SortDataColumn is not null) {
			items.Add(Item("Menu_ClearSort", () => Host?.RequestSort(dataCol, null), IconNameEnum.ArrowSort_Regular));
		}
		return items;
	}

	private List<ContextMenuModelItem?> BuildDataColumnHeaderContextMenuItems(IFastGridView grid, SelectionRect? selectionRect, int? clickedAxisIndex) {
		List<ContextMenuModelItem?> items = [];
		if (clickedAxisIndex is int axis && (uint)axis < (uint)_visibleColumnMap.Count) {
			items.AddRange(BuildSortItems(_visibleColumnMap[axis]));
			items.Add(null);
		}

		items.Add(Item("Menu_CopyColumnNames", () => {
			List<string> names = [];
			if (selectionRect != null) {
				int from = isTransposed ? selectionRect.RectFrom.Row : selectionRect.RectFrom.Column;
				int to = isTransposed ? selectionRect.RectTo.Row : selectionRect.RectTo.Column;
				for (int i = from; i <= to; i++) {
					if ((uint)i < (uint)_visibleColumnMap.Count) {
						names.Add(Data.GetColumnName(_visibleColumnMap[i]));
					}
				}
			} else if (clickedAxisIndex is int idx && (uint)idx < (uint)_visibleColumnMap.Count) {
				names.Add(Data.GetColumnName(_visibleColumnMap[idx]));
			}
			if (names.Count > 0) {
				string.Join(", ", names).CopyToClipboard();
			}
		}, IconNameEnum.Copy_Regular, enabled: selectionRect != null || clickedAxisIndex != null));

		items.Add(Item("Menu_CopyAllColumnNames", () => {
			List<string> names = new(_visibleColumnMap.Count);
			foreach (int dataIdx in _visibleColumnMap) {
				names.Add(Data.GetColumnName(dataIdx));
			}
			string.Join(", ", names).CopyToClipboard();
		}));

		int[] targetDataCols = ResolveTargetDataColumns(selectionRect, clickedAxisIndex);
		if (targetDataCols.Length > 0) {
			items.Add(null);
			items.Add(BuildAlignmentSubmenu(targetDataCols));
		}

		if (!isTransposed && clickedAxisIndex is int colIdx && (uint)colIdx < (uint)_visibleColumnMap.Count) {
			items.Add(Item("Menu_FreezeColumns", () => {
				HashSet<int> frozen = [];
				for (int c = 0; c <= colIdx; c++) {
					frozen.Add(c);
				}
				SetColumnArrange(hidden: [], frozen: frozen);
			}, IconNameEnum.TableFreezeColumn_Regular));

			if (FrozenColumns.Count > 0) {
				items.Add(Item("Menu_UnfreezeColumns", () => SetColumnArrange(hidden: [], frozen: [])));
			}

			if (_visibleColumnMap.Count > targetDataCols.Length && targetDataCols.Length > 0) {
				items.Add(Item("Menu_HideColumn", () => {
					HashSet<int> toHide = [.. targetDataCols];
					_visibleColumnMap.RemoveAll(toHide.Contains);
					SetColumnArrange(hidden: [], frozen: []);
					Layout.ColumnWidths.Clear();
					RefreshDimensions();
					InvalidateAll();
				}, IconNameEnum.EyeOff_Regular));
			}
		}

		items.Add(null);
		items.Add(Item("Menu_CopySelectionTsv", () => grid.CopyCurrentCells(false), enabled: selectionRect != null));
		items.Add(BuildCopyAsMenu(selectionRect != null));
		return items;
	}

	private int[] ResolveTargetDataColumns(SelectionRect? selectionRect, int? clickedAxisIndex) {
		if (selectionRect != null) {
			int from = Math.Max(0, isTransposed ? selectionRect.RectFrom.Row : selectionRect.RectFrom.Column);
			int to = Math.Min(_visibleColumnMap.Count - 1, isTransposed ? selectionRect.RectTo.Row : selectionRect.RectTo.Column);
			if (to >= from && (clickedAxisIndex is null || (clickedAxisIndex.Value >= from && clickedAxisIndex.Value <= to))) {
				int[] selected = new int[to - from + 1];
				for (int i = from; i <= to; i++) {
					selected[i - from] = _visibleColumnMap[i];
				}
				return selected;
			}
		}
		if (clickedAxisIndex is int idx && (uint)idx < (uint)_visibleColumnMap.Count) {
			return [_visibleColumnMap[idx]];
		}
		return [];
	}

	private ContextMenuModelItem BuildAlignmentSubmenu(int[] targetDataCols) {
		bool hasOverride = false;
		for (int i = 0; i < targetDataCols.Length; i++) {
			if (HasColumnAlignmentOverride(targetDataCols[i])) {
				hasOverride = true;
				break;
			}
		}

		List<ContextMenuModelItem> children = [
			Item("Menu_AlignLeft", () => SetColumnAlignment(targetDataCols, ColumnTextAlignment.Left), IconNameEnum.TextAlignLeft_Regular),
			Item("Menu_AlignCenter", () => SetColumnAlignment(targetDataCols, ColumnTextAlignment.Center), IconNameEnum.TextAlignCenter_Regular),
			Item("Menu_AlignRight", () => SetColumnAlignment(targetDataCols, ColumnTextAlignment.Right), IconNameEnum.TextAlignRight_Regular),
			Item("Menu_AlignReset", () => SetColumnAlignment(targetDataCols, null), enabled: hasOverride),
		];
		return new ContextMenuModelItem(L.Get("Menu_ColumnAlignment"), Icon(IconNameEnum.TextAlignLeft_Regular), children);
	}

	private List<ContextMenuModelItem?> BuildRowAxisContextMenuItems(IFastGridView grid, int? clickedRowIndex) {
		List<ContextMenuModelItem?> items = [
			Item("Menu_CopyRowsTsv", () => grid.CopyCurrentCells(false), IconNameEnum.Copy_Regular),
			Item("Menu_CopyRowsWithHeaders", () => grid.CopyCurrentCells(true)),
			BuildCopyAsMenu(true),
		];

		if (!isTransposed && clickedRowIndex is int rowIdx && rowIdx >= 0 && rowIdx < RowCount) {
			items.Add(null);
			items.Add(Item("Menu_FreezeRows", () => {
				HashSet<int> frozen = [];
				for (int r = 0; r <= Math.Min(rowIdx, 63); r++) {
					frozen.Add(r);
				}
				SetRowArrange(hidden: [], frozen: frozen);
			}, IconNameEnum.TableFreezeRow_Regular));

			if (FrozenRows.Count > 0) {
				items.Add(Item("Menu_UnfreezeRows", () => SetRowArrange(hidden: [], frozen: [])));
			}
		}
		return items;
	}

	private List<ContextMenuModelItem?> BuildGridHeaderContextMenuItems(IFastGridView grid) {
		List<ContextMenuModelItem?> items = [
			Item("Menu_SelectAll", grid.SelectAll, gesture: "Ctrl+A"),
			Item("Menu_AutoFitColumns", AutoColumnWidth, IconNameEnum.ArrowAutofitWidth_Regular),
			Item("Menu_ResetColumns", () => {
				if (AppMessageBox.ShowOkCancelWarning(L.Get("Confirm_ResetColumns"))) {
					ResetColumns();
				}
			}),
		];
		if (Host?.HasActiveFilter == true || SortDataColumn is not null) {
			items.Add(null);
			items.Add(Item("Menu_ClearSortAndFilter", () => Host?.RequestClearFilter(), IconNameEnum.FilterDismiss_Regular));
		}
		return items;
	}

	private List<ContextMenuModelItem?> BuildCellContextMenuItems(IFastGridView grid, SelectionRect? selectionRect, FastGridCellAddress cell) {
		bool hasSelection = selectionRect != null;
		List<ContextMenuModelItem?> items = [
			Item("Menu_Copy", () => grid.CopyCurrentCells(false), IconNameEnum.Copy_Regular, "Ctrl+C", hasSelection),
			Item("Menu_CopyWithHeaders", () => grid.CopyCurrentCells(true), gesture: "Ctrl+Shift+C", enabled: hasSelection),
			BuildCopyAsMenu(hasSelection),
			null,
			Item("Menu_ShowCellDetail", () => Host?.RequestShowCellDetail(), IconNameEnum.PanelRight_Regular, "F2"),
		];

		if (cell.Row is int r && cell.Column is int c) {
			(int dataRow, int dataCol) = MapModelToDataAddress(r, c);
			string value = Data.GetCellText(dataRow, dataCol);
			bool canFilter = Host?.CanSortOrFilter == true;
			items.Add(null);
			items.Add(Item("Menu_FilterByValue", () => Host?.RequestFilterByValue(dataCol, value), IconNameEnum.TableSettings_Regular, enabled: canFilter));
			if (Host?.HasActiveFilter == true) {
				items.Add(Item("Menu_ClearFilter", () => Host?.RequestClearFilter(), IconNameEnum.FilterDismiss_Regular));
			}
			items.AddRange(BuildSortItems(dataCol));
		}
		return items;
	}

	public void UpdateRegexConfig(RegexConfigModel? regexConfig) {
		_compiledRegexes.Clear();
		if (regexConfig?.Items != null) {
			foreach (RegexConfigModelItem item in regexConfig.Items) {
				if (item.Regex.IsBlank()) {
					continue;
				}
				Regex? compiled = RegexFactory.Create(item.Regex);
				if (compiled is null) {
					continue;
				}
				_compiledRegexes.Add(new CompiledRegexItem(
					compiled,
					item.EnableBackColor ? item.BackColor.ToMediaColor() : null,
					item.EnableTextColor ? item.TextColor.ToMediaColor() : null
				));
			}
		}
		InvalidateAll();
	}

	public void Dispose() {
		if (_disposed) {
			return;
		}
		_disposed = true;
		Data.RowsChanged -= OnDataRowsChanged;
	}
}
