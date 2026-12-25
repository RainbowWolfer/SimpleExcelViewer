using SimpleExcelViewer.Interfaces;
using System.Text.RegularExpressions;

namespace SimpleExcelViewer.Models;

/// <summary>搜索命中位置（视图行 + 可见列映射下标）。</summary>
public readonly record struct SearchHit(int ViewRow, int MapIndex);

public readonly record struct SearchCountResult(long Total, long Ordinal);

public enum RowFilterMode {
	Contains,
	Equals,
	Regex,
}

/// <summary>
/// 与具体存储格式无关的多核搜索 / 过滤 / 排序引擎。
/// 所有操作都在“视图行”空间进行（rowMap 为视图行 → 数据行映射，null 表示恒等），可安全在后台线程运行并随时取消。
/// </summary>
public static class TableSearch {
	internal static int BlockRows = 16384;

	public static SearchHit? FindNext(
		ITableData data,
		string query,
		bool matchCase,
		IReadOnlyList<int> colMap,
		IReadOnlyList<int>? rowMap,
		int startViewRow,
		int startMapIndex,
		bool forward,
		bool includeStart,
		CancellationToken token
	) {
		int viewRows = rowMap?.Count ?? data.RowCount;
		int mapCount = colMap.Count;
		if (string.IsNullOrEmpty(query) || viewRows <= 0 || mapCount <= 0) {
			return null;
		}

		StringComparison comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
		Func<int, bool>? prefilter = data.CreateRowPrefilter(query, matchCase);
		int dir = forward ? 1 : -1;
		int startRow = Math.Clamp(startViewRow, 0, viewRows - 1);
		int startCol = Math.Clamp(startMapIndex, -1, mapCount);
		int lastCol = forward ? mapCount - 1 : 0;
		int firstCol = forward ? 0 : mapCount - 1;

		// 1) 起始行：起始列之后（含/不含起始格）
		int from = includeStart ? startCol : startCol + dir;
		if (from >= 0 && from < mapCount) {
			int m = CheckRow(startRow, from, lastCol);
			if (m >= 0) {
				return new SearchHit(startRow, m);
			}
		}

		// 2) 其余整行：按块多核并行，取方向上最靠前的命中
		int totalSteps = viewRows - 1;
		if (totalSteps > 0) {
			int blockRows = BlockRows;
			int blocks = (totalSteps + blockRows - 1) / blockRows;
			int window = Math.Max(1, Environment.ProcessorCount * 4);
			for (int b0 = 0; b0 < blocks; b0 += window) {
				token.ThrowIfCancellationRequested();
				int bEnd = Math.Min(blocks, b0 + window);
				SearchHit?[] results = new SearchHit?[bEnd - b0];
				int best = int.MaxValue;
				Parallel.For(b0, bEnd, new ParallelOptions { CancellationToken = token }, b => {
					int kStart = 1 + (b * blockRows);
					int kEnd = Math.Min(viewRows, kStart + blockRows);
					for (int k = kStart; k < kEnd; k++) {
						if (b > Volatile.Read(ref best) || token.IsCancellationRequested) {
							return;
						}
						int v = forward ? (startRow + k) % viewRows : ((startRow - k) % viewRows + viewRows) % viewRows;
						int m = CheckRow(v, firstCol, lastCol);
						if (m >= 0) {
							results[b - b0] = new SearchHit(v, m);
							InterlockedMin(ref best, b);
							return;
						}
					}
				});
				if (best != int.MaxValue) {
					return results[best - b0];
				}
			}
		}

		// 3) 环绕回起始行：起始列之前（以及不含起始格时的起始格本身）
		int to = includeStart ? startCol - dir : startCol;
		if (to >= 0 && to < mapCount && (forward ? to >= firstCol : to <= firstCol)) {
			int m = CheckRow(startRow, firstCol, to);
			if (m >= 0) {
				return new SearchHit(startRow, m);
			}
		}
		return null;

		int CheckRow(int viewRow, int fromIdx, int toIdx) {
			int dataRow = rowMap is null ? viewRow : rowMap[viewRow];
			if (prefilter is not null && !prefilter(dataRow)) {
				return -1;
			}
			for (int m = fromIdx; forward ? m <= toIdx : m >= toIdx; m += dir) {
				string text = data.GetCellText(dataRow, colMap[m]);
				if (text.Length >= query.Length && text.Contains(query, comparison)) {
					return m;
				}
			}
			return -1;
		}
	}

	/// <summary>
	/// 统计全部命中数，以及目标格在行优先顺序中的序号（用于显示“第 3 / 共 120 个”）。
	/// </summary>
	public static SearchCountResult Count(
		ITableData data,
		string query,
		bool matchCase,
		IReadOnlyList<int> colMap,
		IReadOnlyList<int>? rowMap,
		int targetViewRow,
		int targetMapIndex,
		CancellationToken token
	) {
		int viewRows = rowMap?.Count ?? data.RowCount;
		int mapCount = colMap.Count;
		if (string.IsNullOrEmpty(query) || viewRows <= 0 || mapCount <= 0) {
			return new SearchCountResult(0, 0);
		}

		StringComparison comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
		Func<int, bool>? prefilter = data.CreateRowPrefilter(query, matchCase);
		long total = 0;
		long before = 0;
		bool targetMatched = false;
		int blockRows = BlockRows;
		int blocks = (viewRows + blockRows - 1) / blockRows;

		Parallel.For(0, blocks, new ParallelOptions { CancellationToken = token }, b => {
			long localTotal = 0;
			long localBefore = 0;
			int end = Math.Min(viewRows, (b + 1) * blockRows);
			for (int v = b * blockRows; v < end; v++) {
				if ((v & 1023) == 0 && token.IsCancellationRequested) {
					return;
				}
				int dataRow = rowMap is null ? v : rowMap[v];
				if (prefilter is not null && !prefilter(dataRow)) {
					continue;
				}
				for (int m = 0; m < mapCount; m++) {
					string text = data.GetCellText(dataRow, colMap[m]);
					if (text.Length >= query.Length && text.Contains(query, comparison)) {
						localTotal++;
						if (v < targetViewRow || (v == targetViewRow && m < targetMapIndex)) {
							localBefore++;
						} else if (v == targetViewRow && m == targetMapIndex) {
							Volatile.Write(ref targetMatched, true);
						}
					}
				}
			}
			Interlocked.Add(ref total, localTotal);
			Interlocked.Add(ref before, localBefore);
		});

		return new SearchCountResult(total, targetMatched ? before + 1 : 0);
	}

	/// <summary>
	/// 过滤：返回满足条件的数据行（保持 baseRows 的原有顺序）。columns 为参与匹配的数据列。
	/// </summary>
	public static int[] Filter(
		ITableData data,
		string query,
		RowFilterMode mode,
		bool matchCase,
		IReadOnlyList<int> columns,
		IReadOnlyList<int>? baseRows,
		CancellationToken token
	) {
		int count = baseRows?.Count ?? data.RowCount;
		if (count <= 0 || columns.Count == 0) {
			return [];
		}

		StringComparison comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
		Regex? regex = mode == RowFilterMode.Regex ? RegexFactory.Create(query, matchCase ? RegexOptions.None : RegexOptions.IgnoreCase) : null;
		Func<int, bool>? prefilter = mode == RowFilterMode.Contains && query.Length > 0 ? data.CreateRowPrefilter(query, matchCase) : null;

		int blockRows = BlockRows;
		int blocks = (count + blockRows - 1) / blockRows;
		List<int>[] parts = new List<int>[blocks];
		Parallel.For(0, blocks, new ParallelOptions { CancellationToken = token }, b => {
			List<int> local = [];
			int end = Math.Min(count, (b + 1) * blockRows);
			for (int i = b * blockRows; i < end; i++) {
				if ((i & 1023) == 0 && token.IsCancellationRequested) {
					break;
				}
				int dataRow = baseRows is null ? i : baseRows[i];
				if (prefilter is not null && !prefilter(dataRow)) {
					continue;
				}
				for (int c = 0; c < columns.Count; c++) {
					string text = data.GetCellText(dataRow, columns[c]);
					bool hit = mode switch {
						RowFilterMode.Equals => string.Equals(text, query, comparison),
						RowFilterMode.Regex => regex is not null && SafeIsMatch(regex, text),
						_ => query.Length == 0 ? text.Length == 0 : text.Contains(query, comparison),
					};
					if (hit) {
						local.Add(dataRow);
						break;
					}
				}
			}
			parts[b] = local;
		});
		token.ThrowIfCancellationRequested();

		int total = 0;
		foreach (List<int> p in parts) {
			total += p.Count;
		}
		int[] result = new int[total];
		int offset = 0;
		foreach (List<int> p in parts) {
			p.CopyTo(result, offset);
			offset += p.Count;
		}
		return result;
	}

	private static bool SafeIsMatch(Regex regex, string text) {
		try {
			return regex.IsMatch(text);
		} catch (RegexMatchTimeoutException) {
			return false;
		}
	}

	/// <summary>
	/// 排序：自动识别数值列（≥ 90% 非空样本可解析为数字）走数值比较，否则按不区分大小写的序数比较。
	/// 空值 / 非数值永远排在最后，相等值保持原顺序（稳定排序），多核分段排序后归并。
	/// </summary>
	public static int[] Sort(ITableData data, int dataColumn, bool ascending, IReadOnlyList<int>? baseRows, CancellationToken token) {
		int count = baseRows?.Count ?? data.RowCount;
		int[] rows = new int[count];
		for (int i = 0; i < count; i++) {
			rows[i] = baseRows is null ? i : baseRows[i];
		}
		if (count <= 1) {
			return rows;
		}

		if (IsNumericColumn(data, dataColumn, rows)) {
			NumericKey[] keys = new NumericKey[count];
			Parallel.For(0, count, new ParallelOptions { CancellationToken = token }, i => {
				int r = rows[i];
				keys[i] = new NumericKey(data.TryGetCellNumber(r, dataColumn, out double v) ? v : double.NaN, i, r);
			});
			ParallelSort(keys, new NumericKeyComparer(ascending), token);
			for (int i = 0; i < count; i++) {
				rows[i] = keys[i].Row;
			}
		} else {
			TextKey[] keys = new TextKey[count];
			Parallel.For(0, count, new ParallelOptions { CancellationToken = token }, i => {
				int r = rows[i];
				keys[i] = new TextKey(data.GetCellText(r, dataColumn), i, r);
			});
			ParallelSort(keys, new TextKeyComparer(ascending), token);
			for (int i = 0; i < count; i++) {
				rows[i] = keys[i].Row;
			}
		}
		return rows;
	}

	public static bool IsNumericColumn(ITableData data, int dataColumn, IReadOnlyList<int> rows, int maxSamples = 1000) {
		int nonEmpty = 0;
		int numeric = 0;
		int step = Math.Max(1, rows.Count / maxSamples);
		for (int i = 0; i < rows.Count && nonEmpty < maxSamples; i += step) {
			int r = rows[i];
			if (data.TryGetCellNumber(r, dataColumn, out _)) {
				numeric++;
				nonEmpty++;
			} else if (data.GetCellText(r, dataColumn).Length > 0) {
				nonEmpty++;
			}
		}
		return nonEmpty > 0 && numeric >= nonEmpty * 0.9;
	}

	private readonly record struct NumericKey(double Value, int Position, int Row);

	private readonly record struct TextKey(string Value, int Position, int Row);

	private sealed class NumericKeyComparer(bool ascending) : IComparer<NumericKey> {
		public int Compare(NumericKey x, NumericKey y) {
			bool xNan = double.IsNaN(x.Value);
			bool yNan = double.IsNaN(y.Value);
			if (xNan || yNan) {
				if (xNan && yNan) {
					return x.Position.CompareTo(y.Position);
				}
				return xNan ? 1 : -1;
			}
			int c = x.Value.CompareTo(y.Value);
			if (!ascending) {
				c = -c;
			}
			return c != 0 ? c : x.Position.CompareTo(y.Position);
		}
	}

	private sealed class TextKeyComparer(bool ascending) : IComparer<TextKey> {
		public int Compare(TextKey x, TextKey y) {
			bool xEmpty = x.Value.Length == 0;
			bool yEmpty = y.Value.Length == 0;
			if (xEmpty || yEmpty) {
				if (xEmpty && yEmpty) {
					return x.Position.CompareTo(y.Position);
				}
				return xEmpty ? 1 : -1;
			}
			int c = string.Compare(x.Value, y.Value, StringComparison.OrdinalIgnoreCase);
			if (c == 0) {
				c = string.CompareOrdinal(x.Value, y.Value);
			}
			if (!ascending) {
				c = -c;
			}
			return c != 0 ? c : x.Position.CompareTo(y.Position);
		}
	}

	/// <summary>
	/// 多核分段排序 + 两两归并（比较器已含原位置决胜，因此结果稳定且与单线程排序一致）。
	/// </summary>
	internal static void ParallelSort<T>(T[] items, IComparer<T> comparer, CancellationToken token) {
		int n = items.Length;
		int parts = Math.Min(Environment.ProcessorCount, Math.Max(1, n / 65536));
		if (parts <= 1) {
			Array.Sort(items, comparer);
			return;
		}

		int[] bounds = new int[parts + 1];
		for (int p = 0; p <= parts; p++) {
			bounds[p] = (int)((long)n * p / parts);
		}
		Parallel.For(0, parts, new ParallelOptions { CancellationToken = token }, p => {
			Array.Sort(items, bounds[p], bounds[p + 1] - bounds[p], comparer);
		});

		T[] buffer = new T[n];
		T[] src = items;
		T[] dst = buffer;
		List<int> runs = [.. bounds];
		while (runs.Count > 2) {
			token.ThrowIfCancellationRequested();
			List<int> nextRuns = [0];
			int pairCount = (runs.Count - 1) / 2;
			T[] s = src;
			T[] d = dst;
			List<int> r = runs;
			Parallel.For(0, pairCount, new ParallelOptions { CancellationToken = token }, i => {
				int lo = r[i * 2];
				int mid = r[(i * 2) + 1];
				int hi = r[(i * 2) + 2];
				Merge(s, d, lo, mid, hi, comparer);
			});
			for (int i = 0; i < pairCount; i++) {
				nextRuns.Add(runs[(i * 2) + 2]);
			}
			if ((runs.Count - 1) % 2 == 1) {
				int lo = runs[^2];
				int hi = runs[^1];
				Array.Copy(src, lo, dst, lo, hi - lo);
				nextRuns.Add(hi);
			}
			runs = nextRuns;
			(src, dst) = (dst, src);
		}
		if (!ReferenceEquals(src, items)) {
			Array.Copy(src, items, n);
		}
	}

	private static void Merge<T>(T[] src, T[] dst, int lo, int mid, int hi, IComparer<T> comparer) {
		int i = lo;
		int j = mid;
		int k = lo;
		while (i < mid && j < hi) {
			dst[k++] = comparer.Compare(src[j], src[i]) < 0 ? src[j++] : src[i++];
		}
		while (i < mid) {
			dst[k++] = src[i++];
		}
		while (j < hi) {
			dst[k++] = src[j++];
		}
	}

	private static void InterlockedMin(ref int target, int value) {
		int current = Volatile.Read(ref target);
		while (value < current) {
			int original = Interlocked.CompareExchange(ref target, value, current);
			if (original == current) {
				return;
			}
			current = original;
		}
	}
}

/// <summary>
/// 用户正则的安全构造：优先使用线性时间的 NonBacktracking 引擎（杜绝灾难性回溯卡死界面），
/// 不支持的语法（反向引用、环视等）回退到带 20 ms 超时的回溯引擎。
/// </summary>
public static class RegexFactory {
	private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(20);

	public static Regex? Create(string pattern, RegexOptions extraOptions = RegexOptions.None) {
		if (string.IsNullOrEmpty(pattern)) {
			return null;
		}
		try {
			return new Regex(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | extraOptions, MatchTimeout);
		} catch (NotSupportedException) {
		} catch (ArgumentException) {
			return null;
		}
		try {
			return new Regex(pattern, RegexOptions.CultureInvariant | extraOptions, MatchTimeout);
		} catch (ArgumentException) {
			return null;
		}
	}
}
