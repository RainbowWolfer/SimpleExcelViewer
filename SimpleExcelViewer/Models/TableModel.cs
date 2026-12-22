using FastWpfGrid;
using RW.Common.Helpers;
using RW.Common.WPF.Helpers;
using RW.Common.WPF.Models;
using SimpleExcelViewer.Enums;
using SimpleExcelViewer.Interfaces;
using SimpleExcelViewer.Services;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace SimpleExcelViewer.Models;

public class TableModel : FastGridModelBase, IDisposable {
	private static readonly Color SearchActiveBg = Color.FromRgb(254, 240, 138);
	private static readonly Color SearchActiveFg = Color.FromRgb(113, 63, 18);
	private static readonly Color SearchActiveBorder = Color.FromRgb(234, 88, 12);
	private static readonly Color SearchPassiveBg = Color.FromRgb(254, 249, 195);

	public ITableData Data { get; }

	private List<int> _visibleColumnMap = [];
	public IReadOnlyList<int> CurrentColumnMap => _visibleColumnMap;

	private bool isTransposed = false;
	private ColumnHeaderType columnHeaderType;
	private bool _disposed;

	private string? _searchQuery;
	private bool _searchMatchCase;
	private int? _matchDataRow;
	private int? _matchDataCol;

	public override bool EnableDragReorderColumn => !isTransposed;

	public bool IsTransposed {
		get => isTransposed;
		set {
			if (isTransposed != value) {
				isTransposed = value;
				SetColumnArrange(hidden: [], frozen: []);
				SetRowArrange(hidden: [], frozen: []);
				RefreshDimensions();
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

	private readonly List<CompiledRegexItem> _compiledRegexes = [];

	private sealed class CompiledRegexItem(Regex pattern, Color? backgroundColor, Color? foregroundColor) {
		public Regex Pattern { get; } = pattern;
		public Color? BackgroundColor { get; } = backgroundColor;
		public Color? ForegroundColor { get; } = foregroundColor;
	}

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
		if (_visibleColumnMap.Count == 0 && Data.ColumnCount > 0) {
			_visibleColumnMap = [.. Enumerable.Range(0, Data.ColumnCount)];
		}

		int visibleDataColumnCount = _visibleColumnMap.Count;
		int dataRowCount = Data.RowCount;

		if (IsTransposed) {
			UpdateColumnAndRowCount(dataRowCount, visibleDataColumnCount, recountColumnWidths: false);
		} else {
			UpdateColumnAndRowCount(visibleDataColumnCount, dataRowCount, recountColumnWidths: false);
		}
	}

	public void ResetColumns() {
		_visibleColumnMap = [.. Enumerable.Range(0, Data.ColumnCount)];
		SetColumnArrange(hidden: [], frozen: []);
		SetRowArrange(hidden: [], frozen: []);
		RefreshDimensions();
		InvalidateAll();
	}

	public void UpdateColumns(IEnumerable<int>? orderedVisibleIndices) {
		if (orderedVisibleIndices is null) {
			return;
		}

		_visibleColumnMap = [.. orderedVisibleIndices];
		SetColumnArrange(hidden: [], frozen: []);
		RefreshDimensions();
		AutoColumnWidth();
		InvalidateAll();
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

	public bool TryMapDataToModelAddress(int dataRow, int dataCol, out int modelRow, out int modelCol) {
		int mappedCol = -1;
		for (int i = 0; i < _visibleColumnMap.Count; i++) {
			if (_visibleColumnMap[i] == dataCol) {
				mappedCol = i;
				break;
			}
		}

		if (mappedCol < 0 || dataRow < 0 || dataRow >= Data.RowCount) {
			modelRow = -1;
			modelCol = -1;
			return false;
		}

		if (isTransposed) {
			modelRow = mappedCol;
			modelCol = dataRow;
		} else {
			modelRow = dataRow;
			modelCol = mappedCol;
		}
		return true;
	}

	public (int DataRow, int DataCol) MapModelToDataAddress(int modelRow, int modelCol) {
		if (isTransposed) {
			int dCol = (uint)modelRow < (uint)_visibleColumnMap.Count ? _visibleColumnMap[modelRow] : 0;
			int dRow = Math.Max(0, modelCol);
			return (dRow, dCol);
		} else {
			int dCol = (uint)modelCol < (uint)_visibleColumnMap.Count ? _visibleColumnMap[modelCol] : 0;
			int dRow = Math.Max(0, modelRow);
			return (dRow, dCol);
		}
	}

	public SelectionRect? SelectionRect {
		get => GetProperty(() => SelectionRect);
		set => SetProperty(() => SelectionRect, value);
	}

	public override void SelectionChanged(SelectionRect? selectionRect) {
		base.SelectionChanged(selectionRect);
		SelectionRect = selectionRect;
	}

	public override string GetColumnHeaderText(int column) {
		if (IsTransposed) {
			return $"Row {column + 1}";
		}
		if ((uint)column >= (uint)_visibleColumnMap.Count) {
			return string.Empty;
		}
		return FormatColumnName(_visibleColumnMap[column]);
	}

	public override string GetRowHeaderText(int row) {
		if (IsTransposed) {
			if ((uint)row >= (uint)_visibleColumnMap.Count) {
				return string.Empty;
			}
			return FormatColumnName(_visibleColumnMap[row]);
		}
		return (row + 1).ToString();
	}

	private string FormatColumnName(int dataColIndex) {
		string name = Data.GetColumnName(dataColIndex);
		return ColumnHeaderType switch {
			ColumnHeaderType.Name => name,
			ColumnHeaderType.Name_Index => $"{name} ({dataColIndex})",
			ColumnHeaderType.Name_Number => $"{name} ({dataColIndex + 1})",
			ColumnHeaderType.Name_Alphabet => $"{name} ({(dataColIndex + 1).IndexToColumn()})",
			_ => name,
		};
	}

	public override string GetCellText(int row, int column) {
		if (IsTransposed) {
			if ((uint)row >= (uint)_visibleColumnMap.Count) {
				return string.Empty;
			}
			return Data.GetCellText(column, _visibleColumnMap[row]);
		} else {
			if ((uint)column >= (uint)_visibleColumnMap.Count) {
				return string.Empty;
			}
			return Data.GetCellText(row, _visibleColumnMap[column]);
		}
	}

	public override IContextMenuCreator? GetContextMenu(IFastGridView grid, SelectionRect? selectionRect, FastGridCellAddress cell) {
		IEnumerable<ContextMenuModelItem> items;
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
			items = BuildCellContextMenuItems(grid, selectionRect);
		} else {
			return null;
		}

		List<ContextMenuModelItem> materialized = [.. items];
		if (materialized.Count == 0) {
			return null;
		}

		ContextMenuModelEx contextMenu = [.. materialized];
		return contextMenu;
	}

	private IEnumerable<ContextMenuModelItem> BuildDataColumnHeaderContextMenuItems(
		IFastGridView grid,
		SelectionRect? selectionRect,
		int? clickedAxisIndex
	) {
		yield return new ContextMenuModelItem("Copy selected column name(s)", "", () => {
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
		}) {
			IsEnabled = selectionRect != null || clickedAxisIndex != null,
		};

		yield return new ContextMenuModelItem("Copy all visible column names", "", () => {
			List<string> names = new(_visibleColumnMap.Count);
			foreach (int dataIdx in _visibleColumnMap) {
				names.Add(Data.GetColumnName(dataIdx));
			}
			string.Join(", ", names).CopyToClipboard();
		});

		if (!isTransposed && clickedAxisIndex is int colIdx && (uint)colIdx < (uint)_visibleColumnMap.Count) {
			yield return new ContextMenuModelItem("Freeze up to this column", "", () => {
				HashSet<int> frozen = [];
				for (int c = 0; c <= colIdx; c++) {
					frozen.Add(c);
				}
				SetColumnArrange(hidden: [], frozen: frozen);
			});

			if (FrozenColumns.Count > 0) {
				yield return new ContextMenuModelItem("Unfreeze columns", "", () => {
					SetColumnArrange(hidden: [], frozen: []);
				});
			}

			if (_visibleColumnMap.Count > 1) {
				yield return new ContextMenuModelItem("Hide this column", "", () => {
					_visibleColumnMap.RemoveAt(colIdx);
					SetColumnArrange(hidden: [], frozen: []);
					RefreshDimensions();
					InvalidateAll();
				});
			}
		}

		yield return new ContextMenuModelItem("Copy selection values (TSV)", "", () => grid.CopyCurrentCells(false)) {
			IsEnabled = selectionRect != null,
		};
	}

	private IEnumerable<ContextMenuModelItem> BuildRowAxisContextMenuItems(IFastGridView grid, int? clickedRowIndex) {
		yield return new ContextMenuModelItem("Copy selected row(s) (TSV)", "", () => grid.CopyCurrentCells(false));
		yield return new ContextMenuModelItem("Copy selected row(s) with headers", "", () => grid.CopyCurrentCells(true));

		if (!isTransposed && clickedRowIndex is int rowIdx && rowIdx >= 0 && rowIdx < RowCount) {
			yield return new ContextMenuModelItem("Freeze up to this row", "", () => {
				HashSet<int> frozen = [];
				for (int r = 0; r <= Math.Min(rowIdx, 32); r++) {
					frozen.Add(r);
				}
				SetRowArrange(hidden: [], frozen: frozen);
			});

			if (FrozenRows.Count > 0) {
				yield return new ContextMenuModelItem("Unfreeze rows", "", () => {
					SetRowArrange(hidden: [], frozen: []);
				});
			}
		}
	}

	private IEnumerable<ContextMenuModelItem> BuildGridHeaderContextMenuItems(IFastGridView grid) {
		yield return new ContextMenuModelItem("Select all", "", grid.SelectAll);
		yield return new ContextMenuModelItem("Auto fit visible columns", "", AutoColumnWidth);
		yield return new ContextMenuModelItem("Reset columns & unfreeze all", "", ResetColumns);
	}

	private IEnumerable<ContextMenuModelItem> BuildCellContextMenuItems(IFastGridView grid, SelectionRect? selectionRect) {
		yield return new ContextMenuModelItem("Copy (Ctrl+C)", "", () => grid.CopyCurrentCells(false)) {
			IsEnabled = selectionRect != null,
		};
		yield return new ContextMenuModelItem("Copy with Headers (Ctrl+Shift+C)", "", () => grid.CopyCurrentCells(true)) {
			IsEnabled = selectionRect != null,
		};
	}

	public override FastGridCell GetCell(IFastGridView view, int row, int column) {
		int realDataRow;
		int realDataCol;
		if (IsTransposed) {
			if ((uint)row >= (uint)_visibleColumnMap.Count) {
				return FastGridCell.Empty;
			}
			realDataCol = _visibleColumnMap[row];
			realDataRow = column;
		} else {
			if ((uint)column >= (uint)_visibleColumnMap.Count) {
				return FastGridCell.Empty;
			}
			realDataCol = _visibleColumnMap[column];
			realDataRow = row;
		}

		string cellText = Data.GetCellText(realDataRow, realDataCol);

		// 1. 当前搜索焦点单元格高亮（最高优先级）
		if (_matchDataRow == realDataRow && _matchDataCol == realDataCol) {
			return FastGridCell.CreateText(
				cellText,
				RenderTextAlignment.Right,
				backgroundColor: SearchActiveBg,
				fontColor: SearchActiveFg,
				borderColor: SearchActiveBorder,
				isBold: true
			);
		}

		Color? bgColor = null;
		Color? fgColor = null;

		// 2. 搜索词全局视口高亮
		if (_searchQuery != null && cellText.Length >= _searchQuery.Length) {
			StringComparison cmp = _searchMatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
			if (cellText.Contains(_searchQuery, cmp)) {
				bgColor = SearchPassiveBg;
			}
		}

		// 3. 正则表达式条件染色
		if (_compiledRegexes.Count > 0 && cellText.Length > 0) {
			for (int i = 0; i < _compiledRegexes.Count; i++) {
				CompiledRegexItem cachedItem = _compiledRegexes[i];
				if (cachedItem.Pattern.IsMatch(cellText)) {
					if (cachedItem.BackgroundColor != null) {
						bgColor ??= cachedItem.BackgroundColor;
					}
					if (cachedItem.ForegroundColor != null) {
						fgColor = cachedItem.ForegroundColor;
					}
					break;
				}
			}
		}

		return FastGridCell.CreateText(cellText, RenderTextAlignment.Right, bgColor, fgColor);
	}

	public void UpdateRegexConfig(RegexConfigModel? regexConfig) {
		_compiledRegexes.Clear();

		if (regexConfig?.Items != null) {
			foreach (RegexConfigModelItem item in regexConfig.Items) {
				if (item.Regex.IsBlank()) {
					continue;
				}

				try {
					Regex compiledRegex = new(item.Regex, RegexOptions.Compiled);
					CompiledRegexItem cachedItem = new(
						pattern: compiledRegex,
						backgroundColor: item.EnableBackColor ? item.BackColor.ToMediaColor() : null,
						foregroundColor: item.EnableTextColor ? item.TextColor.ToMediaColor() : null
					);
					_compiledRegexes.Add(cachedItem);
				} catch (ArgumentException) {
				}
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