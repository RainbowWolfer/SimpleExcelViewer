using SimpleExcelViewer.Interfaces;
using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace SimpleExcelViewer.Models;

/// <summary>
/// 零小对象碎片、基于 64 位扁平页式切片 + SIMD SearchValues + 多核并行分块的极速 CSV/TSV 数据表。
/// 每个单元格仅占用连续数组中的 8 字节 ulong：
/// - Bits 0..31  (32 bits): Chunk 内字节起始偏移 Start
/// - Bits 32..62 (31 bits): 字节长度 Length
/// - Bit 63      (1 bit)  : 是否包含需要反转义的 "" 双引号 (HasEscapedQuote)
/// </summary>
public sealed class FastDelimitedTableData : ITableData {
	private const ulong EscapedQuoteFlag = 1UL << 63;
	private const int PageShift = 14; // 每页 16384 行
	private const int PageSize = 1 << PageShift; // 16384
	private const int PageMask = PageSize - 1;

	public sealed class RowPage(int columnCount, int capacity = PageSize) {
		public readonly int[] RowChunkIds = new int[capacity];
		public readonly int[] RowStartOffsets = new int[capacity];
		public readonly int[] RowByteLengths = new int[capacity];
		public readonly ulong[] Cells = new ulong[capacity * columnCount];
		public int Count;
	}

	private readonly Encoding _encoding;
	private readonly byte _delimiterByte;
	private readonly SearchValues<byte> _unquotedScanValues;
	private readonly Lock _publishLock = new();

	private string[] _columnNames = [];
	private byte[][] _chunks = [];
	private int _chunkCount;
	private RowPage[] _pages = [];
	private int _pageCount;
	private volatile int _rowCount;
	private volatile bool _isLoading;
	private volatile bool _isCompleted;

	public string SheetName { get; }
	public int RowCount => _rowCount;
	public int ColumnCount => _columnNames.Length;
	public bool IsLoading => _isLoading;
	public bool IsCompleted => _isCompleted;

	public event Action? RowsChanged;

	public FastDelimitedTableData(string sheetName, Encoding encoding, char delimiter) {
		SheetName = sheetName;
		_encoding = encoding;
		_delimiterByte = (byte)delimiter;
		_unquotedScanValues = SearchValues.Create([_delimiterByte, (byte)'\r', (byte)'\n']);
		_chunks = new byte[16][];
		_pages = new RowPage[32];
		_isLoading = true;
	}

	public void SetHeader(string[] columnNames) {
		_columnNames = columnNames;
	}

	public int RegisterChunk(byte[] chunk) {
		lock (_publishLock) {
			if (_chunkCount == _chunks.Length) {
				byte[][] next = new byte[_chunks.Length * 2][];
				Array.Copy(_chunks, next, _chunkCount);
				_chunks = next;
			}
			int id = _chunkCount;
			_chunks[id] = chunk;
			_chunkCount = id + 1;
			return id;
		}
	}

	/// <summary>
	/// 用全量解析结果原子替换抢跑首屏页（仅在全量第一批追平超过首屏行数时切换一次，无缝衔接后续增量追加）。
	/// </summary>
	public void ReplacePagesAndPublish(List<RowPage> newPages, int totalRows, bool notify = true) {
		lock (_publishLock) {
			RowPage[] arr = new RowPage[Math.Max(32, newPages.Count * 2)];
			for (int i = 0; i < newPages.Count; i++) {
				arr[i] = newPages[i];
			}
			_pages = arr;
			_pageCount = newPages.Count;
			_rowCount = totalRows;
		}
		if (notify) {
			RowsChanged?.Invoke();
		}
	}

	public void AppendPagesAndPublish(IReadOnlyList<RowPage> pagesToAppend, bool notify = true) {
		if (pagesToAppend.Count == 0) {
			return;
		}

		lock (_publishLock) {
			int addedRows = 0;
			int colCount = _columnNames.Length;

			for (int p = 0; p < pagesToAppend.Count; p++) {
				RowPage incoming = pagesToAppend[p];
				if (incoming.Count == 0) {
					continue;
				}

				int srcIdx = 0;
				// 先把上一页未满的尾巴填满，保证除最后一页外每页严格等于 PageSize（16384），使随机访问保持 O(1) 位运算索引！
				if (_pageCount > 0 && _pages[_pageCount - 1].Count < PageSize) {
					RowPage tail = _pages[_pageCount - 1];
					int space = PageSize - tail.Count;
					int copyRows = Math.Min(space, incoming.Count);

					Array.Copy(incoming.RowChunkIds, 0, tail.RowChunkIds, tail.Count, copyRows);
					Array.Copy(incoming.RowStartOffsets, 0, tail.RowStartOffsets, tail.Count, copyRows);
					Array.Copy(incoming.RowByteLengths, 0, tail.RowByteLengths, tail.Count, copyRows);
					Array.Copy(incoming.Cells, 0, tail.Cells, tail.Count * colCount, copyRows * colCount);

					tail.Count += copyRows;
					addedRows += copyRows;
					srcIdx += copyRows;
				}

				if (srcIdx < incoming.Count) {
					int rem = incoming.Count - srcIdx;
					RowPage newPage;
					if (srcIdx == 0 && incoming.RowChunkIds.Length == PageSize) {
						newPage = incoming;
					} else {
						newPage = new RowPage(colCount, PageSize);
						Array.Copy(incoming.RowChunkIds, srcIdx, newPage.RowChunkIds, 0, rem);
						Array.Copy(incoming.RowStartOffsets, srcIdx, newPage.RowStartOffsets, 0, rem);
						Array.Copy(incoming.RowByteLengths, srcIdx, newPage.RowByteLengths, 0, rem);
						Array.Copy(incoming.Cells, srcIdx * colCount, newPage.Cells, 0, rem * colCount);
						newPage.Count = rem;
					}

					if (_pageCount == _pages.Length) {
						RowPage[] next = new RowPage[_pages.Length * 2];
						Array.Copy(_pages, next, _pageCount);
						_pages = next;
					}
					_pages[_pageCount] = newPage;
					_pageCount++;
					addedRows += rem;
				}
			}

			_rowCount += addedRows;
		}

		if (notify) {
			RowsChanged?.Invoke();
		}
	}

	public void MarkCompleted(bool completed = true) {
		_isLoading = false;
		_isCompleted = completed;
		RowsChanged?.Invoke();
	}

	public string GetColumnName(int index) {
		string[] cols = _columnNames;
		return (uint)index < (uint)cols.Length ? cols[index] : string.Empty;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public string GetCellText(int row, int column) {
		int totalRows = _rowCount;
		int colCount = _columnNames.Length;
		if ((uint)row >= (uint)totalRows || (uint)column >= (uint)colCount) {
			return string.Empty;
		}

		RowPage[] pages = _pages;
		byte[][] chunks = _chunks;
		int pageIndex = row >> PageShift;
		int rowInPage = row & PageMask;
		if ((uint)pageIndex >= (uint)pages.Length) {
			return string.Empty;
		}

		RowPage? page = pages[pageIndex];
		if (page is null || rowInPage >= page.Count) {
			return string.Empty;
		}

		ulong packed = page.Cells[(rowInPage * colCount) + column];
		int length = (int)((packed >> 32) & 0x7FFFFFFFUL);
		if (length == 0) {
			return string.Empty;
		}

		int start = (int)(packed & 0xFFFFFFFFUL);
		int chunkId = page.RowChunkIds[rowInPage];
		byte[] chunk = chunks[chunkId];

		string decoded = _encoding.GetString(chunk, start, length);
		if ((packed & EscapedQuoteFlag) != 0) {
			return decoded.Replace("\"\"", "\"");
		}
		return decoded;
	}

	public bool TryFindNext(
		string query,
		int startRow,
		int startCol,
		bool forward,
		bool matchCase,
		IReadOnlyList<int>? visibleColumnMap,
		bool isTransposed,
		out int foundDataRow,
		out int foundDataCol
	) {
		foundDataRow = -1;
		foundDataCol = -1;
		int totalRows = _rowCount;
		int totalCols = _columnNames.Length;
		if (string.IsNullOrEmpty(query) || totalRows <= 0 || totalCols <= 0) {
			return false;
		}

		IReadOnlyList<int> colMap = visibleColumnMap is { Count: > 0 } ? visibleColumnMap : CreateDefaultMap(totalCols);
		int mapCount = colMap.Count;
		if (mapCount == 0) {
			return false;
		}

		StringComparison comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

		// ASCII 关键字字节级整行快速预筛：99% 不匹配的行零字符串解码直接跳过！
		byte[]? asciiLower = null;
		byte[]? asciiUpper = null;
		SearchValues<byte>? firstCharFilter = null;
		if (IsPureAscii(query)) {
			asciiLower = new byte[query.Length];
			asciiUpper = new byte[query.Length];
			for (int i = 0; i < query.Length; i++) {
				char ch = query[i];
				asciiLower[i] = (byte)(matchCase ? ch : char.ToLowerInvariant(ch));
				asciiUpper[i] = (byte)(matchCase ? ch : char.ToUpperInvariant(ch));
			}
			firstCharFilter = asciiLower[0] == asciiUpper[0]
				? SearchValues.Create([asciiLower[0]])
				: SearchValues.Create([asciiLower[0], asciiUpper[0]]);
		}

		RowPage[] pages = _pages;
		byte[][] chunks = _chunks;

		// 统一按数据行优先扫描（即使在转置视图下也能毫秒级扫完百万数据行）
		int curRow = Math.Clamp(startRow, 0, totalRows - 1);
		int curMapIdx = 0;
		for (int m = 0; m < mapCount; m++) {
			if (colMap[m] == startCol) {
				curMapIdx = m;
				break;
			}
		}

		int step = forward ? 1 : -1;
		int initialMapStart = curMapIdx + step;

		for (int rStep = 0; rStep <= totalRows; rStep++) {
			int r;
			int cStart;
			int cEnd;

			if (rStep == 0) {
				r = curRow;
				if (forward) {
					cStart = initialMapStart;
					cEnd = mapCount;
				} else {
					cStart = initialMapStart;
					cEnd = -1;
				}
			} else if (rStep == totalRows) {
				// 环绕回起始行的前半截
				r = curRow;
				if (forward) {
					cStart = 0;
					cEnd = curMapIdx + 1;
				} else {
					cStart = mapCount - 1;
					cEnd = curMapIdx - 1;
				}
			} else {
				r = forward
					? (curRow + rStep) % totalRows
					: (curRow - rStep + totalRows) % totalRows;
				cStart = forward ? 0 : mapCount - 1;
				cEnd = forward ? mapCount : -1;
			}

			if ((forward && cStart >= cEnd) || (!forward && cStart <= cEnd)) {
				continue;
			}

			int pageIdx = r >> PageShift;
			int rowInPage = r & PageMask;
			RowPage? page = (uint)pageIdx < (uint)pages.Length ? pages[pageIdx] : null;
			if (page is null || rowInPage >= page.Count) {
				continue;
			}

			// 整行字节预筛（ASCII 模式零分配秒跳整行！）
			if (firstCharFilter != null && asciiLower != null && asciiUpper != null) {
				byte[] rowChunk = chunks[page.RowChunkIds[rowInPage]];
				ReadOnlySpan<byte> rowSpan = rowChunk.AsSpan(page.RowStartOffsets[rowInPage], page.RowByteLengths[rowInPage]);
				if (!RowMightContainAscii(rowSpan, firstCharFilter, asciiLower, asciiUpper)) {
					continue;
				}
			}

			for (int m = cStart; m != cEnd; m += step) {
				int dataCol = colMap[m];
				string text = GetCellText(r, dataCol);
				if (text.Length >= query.Length && text.Contains(query, comparison)) {
					foundDataRow = r;
					foundDataCol = dataCol;
					return true;
				}
			}
		}

		return false;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static bool RowMightContainAscii(
		ReadOnlySpan<byte> rowSpan,
		SearchValues<byte> firstCharFilter,
		byte[] lower,
		byte[] upper
	) {
		int patLen = lower.Length;
		ReadOnlySpan<byte> s = rowSpan;
		while (s.Length >= patLen) {
			int idx = s.IndexOfAny(firstCharFilter);
			if (idx < 0 || s.Length - idx < patLen) {
				return false;
			}
			bool match = true;
			int quoteSkips = 0;
			for (int k = 1; k < patLen; k++) {
				int pos = idx + k + quoteSkips;
				if (pos >= s.Length) {
					match = false;
					break;
				}
				byte b = s[pos];
				// 兼容转义双引号 ""
				if (b == (byte)'"' && lower[k] == (byte)'"' && pos + 1 < s.Length && s[pos + 1] == (byte)'"') {
					quoteSkips++;
				}
				if (b != lower[k] && b != upper[k]) {
					match = false;
					break;
				}
			}
			if (match) {
				return true;
			}
			s = s[(idx + 1)..];
		}
		return false;
	}

	private static bool IsPureAscii(string s) {
		foreach (char c in s) {
			if (c > 127) {
				return false;
			}
		}
		return true;
	}

	private static int[] CreateDefaultMap(int count) {
		int[] map = new int[count];
		for (int i = 0; i < count; i++) {
			map[i] = i;
		}
		return map;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static ulong PackCell(int start, int length, bool hasEscapedQuote) {
		ulong packed = ((uint)start) | (((ulong)(uint)length) << 32);
		if (hasEscapedQuote) {
			packed |= EscapedQuoteFlag;
		}
		return packed;
	}

	/// <summary>
	/// 解析表头第一行，返回列标题数组及下一行在缓冲区中的起始字节位置。
	/// </summary>
	public static (string[] Headers, int NextOffset) ParseHeaderRow(
		ReadOnlySpan<byte> span,
		Encoding encoding,
		byte delimiterByte
	) {
		List<string> headers = new(32);
		int pos = 0;
		int len = span.Length;

		if (len == 0) {
			return ([], 0);
		}

		while (pos <= len) {
			if (pos == len) {
				headers.Add($"Column {headers.Count + 1}");
				break;
			}

			if (span[pos] == (byte)'"') {
				// 引号包裹列头
				int contentStart = pos + 1;
				int cursor = contentStart;
				bool hasEscaped = false;
				int contentEnd = len;

				while (cursor < len) {
					int qRel = span[cursor..].IndexOf((byte)'"');
					if (qRel < 0) {
						contentEnd = len;
						cursor = len;
						break;
					}
					int qPos = cursor + qRel;
					if (qPos + 1 < len && span[qPos + 1] == (byte)'"') {
						hasEscaped = true;
						cursor = qPos + 2;
					} else {
						contentEnd = qPos;
						cursor = qPos + 1;
						break;
					}
				}

				string raw = encoding.GetString(span.Slice(contentStart, contentEnd - contentStart));
				if (hasEscaped) {
					raw = raw.Replace("\"\"", "\"");
				}
				headers.Add(raw);

				// 跳到下一个分隔符或行尾
				while (cursor < len && span[cursor] != delimiterByte && span[cursor] != (byte)'\r' && span[cursor] != (byte)'\n') {
					cursor++;
				}
				if (cursor >= len) {
					pos = len;
					break;
				}
				if (span[cursor] == delimiterByte) {
					pos = cursor + 1;
					continue;
				}
				pos = AdvanceNewline(span, cursor);
				break;
			} else {
				int start = pos;
				int cursor = pos;
				while (cursor < len && span[cursor] != delimiterByte && span[cursor] != (byte)'\r' && span[cursor] != (byte)'\n') {
					cursor++;
				}
				string name = encoding.GetString(span.Slice(start, cursor - start)).Trim();
				headers.Add(name);

				if (cursor >= len) {
					pos = len;
					break;
				}
				if (span[cursor] == delimiterByte) {
					pos = cursor + 1;
					continue;
				}
				pos = AdvanceNewline(span, cursor);
				break;
			}
		}

		return ([.. headers], pos);
	}

	/// <summary>
	/// SIMD 加速 RFC 4180 数据区块解析器（可安全在任意线程/多核 Parallel.For 中无锁独立运行）。
	/// </summary>
	public List<RowPage> ParseChunkSlice(
		int chunkId,
		byte[] chunk,
		int sliceStart,
		int sliceEnd,
		int maxRows = int.MaxValue
	) {
		List<RowPage> pages = [];
		int colCount = _columnNames.Length;
		if (colCount <= 0 || sliceStart >= sliceEnd) {
			return pages;
		}

		byte delimiter = _delimiterByte;
		SearchValues<byte> unquotedStops = _unquotedScanValues;
		ReadOnlySpan<byte> buffer = chunk.AsSpan(0, sliceEnd);

		RowPage currentPage = new(colCount, Math.Min(PageSize, maxRows));
		pages.Add(currentPage);

		int pos = sliceStart;
		int parsedRows = 0;

		while (pos < sliceEnd && parsedRows < maxRows) {
			// 跳过文件末尾纯空行
			if (pos == sliceEnd - 1 && (buffer[pos] == (byte)'\r' || buffer[pos] == (byte)'\n')) {
				break;
			}

			if (currentPage.Count == currentPage.RowChunkIds.Length) {
				currentPage = new RowPage(colCount, PageSize);
				pages.Add(currentPage);
			}

			int rowSlot = currentPage.Count;
			int cellBase = rowSlot * colCount;
			int rowStartOffset = pos;
			int col = 0;
			bool lineEnded = false;

			while (!lineEnded) {
				if (pos >= sliceEnd) {
					if (col < colCount) {
						currentPage.Cells[cellBase + col] = 0UL;
					}
					lineEnded = true;
					break;
				}

				byte first = buffer[pos];
				if (first == (byte)'"') {
					// RFC 4180 双引号包裹字段
					int contentStart = pos + 1;
					int cursor = contentStart;
					bool hasEscaped = false;
					int contentEnd = sliceEnd;

					while (cursor < sliceEnd) {
						int qRel = buffer[cursor..].IndexOf((byte)'"');
						if (qRel < 0) {
							contentEnd = sliceEnd;
							cursor = sliceEnd;
							break;
						}
						int qPos = cursor + qRel;
						if (qPos + 1 < sliceEnd && buffer[qPos + 1] == (byte)'"') {
							hasEscaped = true;
							cursor = qPos + 2;
						} else {
							contentEnd = qPos;
							cursor = qPos + 1;
							break;
						}
					}

					if (col < colCount) {
						currentPage.Cells[cellBase + col] = PackCell(contentStart, contentEnd - contentStart, hasEscaped);
					}
					col++;

					if (cursor < sliceEnd && buffer[cursor] == delimiter) {
						pos = cursor + 1;
					} else if (cursor < sliceEnd && (buffer[cursor] == (byte)'\r' || buffer[cursor] == (byte)'\n')) {
						pos = AdvanceNewline(buffer, cursor);
						lineEnded = true;
					} else {
						// 容错：闭合引号后跟了空白或其他字符，扫到下一个分隔符或换行符
						int stopRel = buffer[cursor..].IndexOfAny(unquotedStops);
						if (stopRel < 0) {
							pos = sliceEnd;
							lineEnded = true;
						} else {
							int stopPos = cursor + stopRel;
							if (buffer[stopPos] == delimiter) {
								pos = stopPos + 1;
							} else {
								pos = AdvanceNewline(buffer, stopPos);
								lineEnded = true;
							}
						}
					}
				} else {
					// 普通非引号字段：直接用硬件 SIMD SearchValues 一步跨过整格内容！
					int stopRel = buffer[pos..].IndexOfAny(unquotedStops);
					if (stopRel < 0) {
						if (col < colCount) {
							currentPage.Cells[cellBase + col] = PackCell(pos, sliceEnd - pos, false);
						}
						pos = sliceEnd;
						lineEnded = true;
					} else {
						int stopPos = pos + stopRel;
						if (col < colCount) {
							currentPage.Cells[cellBase + col] = PackCell(pos, stopRel, false);
						}
						col++;

						byte stopByte = buffer[stopPos];
						if (stopByte == delimiter) {
							pos = stopPos + 1;
							// 如果行尾恰好以分隔符结束（如 "a,b,\r\n"），下一轮补一格空列并收尾
							if (pos < sliceEnd && (buffer[pos] == (byte)'\r' || buffer[pos] == (byte)'\n')) {
								if (col < colCount) {
									currentPage.Cells[cellBase + col] = 0UL;
								}
								pos = AdvanceNewline(buffer, pos);
								lineEnded = true;
							}
						} else {
							pos = AdvanceNewline(buffer, stopPos);
							lineEnded = true;
						}
					}
				}
			}

			currentPage.RowChunkIds[rowSlot] = chunkId;
			currentPage.RowStartOffsets[rowSlot] = rowStartOffset;
			currentPage.RowByteLengths[rowSlot] = Math.Max(0, pos - rowStartOffset);
			currentPage.Count++;
			parsedRows++;
		}

		if (pages[^1].Count == 0) {
			pages.RemoveAt(pages.Count - 1);
		}
		return pages;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static int AdvanceNewline(ReadOnlySpan<byte> span, int newlinePos) {
		if (newlinePos < span.Length && span[newlinePos] == (byte)'\r') {
			return (newlinePos + 1 < span.Length && span[newlinePos + 1] == (byte)'\n')
				? newlinePos + 2
				: newlinePos + 1;
		}
		return Math.Min(span.Length, newlinePos + 1);
	}

	public void Dispose() {
		lock (_publishLock) {
			_chunks = [];
			_pages = [];
			_chunkCount = 0;
			_pageCount = 0;
			_rowCount = 0;
		}
	}
}