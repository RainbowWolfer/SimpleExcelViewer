using SimpleExcelViewer.Interfaces;
using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace SimpleExcelViewer.Models;

/// <summary>
/// 零小对象碎片、基于 64 位扁平页式切片 + SIMD SearchValues + 多核并行分块 + 只读 MemoryMappedFile 零拷贝支撑的极速 CSV/TSV 数据表。
/// 每个单元格仅占用连续数组中的 8 字节 ulong：
/// - Bits 0..31  (32 bits): Chunk 内字节起始偏移 Start
/// - Bits 32..62 (31 bits): 字节长度 Length
/// - Bit 63      (1 bit)  : 是否包含需要反转义的 "" 双引号 (HasEscapedQuote)
/// 大文件通过多个 64 位文件偏移窗口映射到同一 MemoryMappedByteSource，既消除数 GB 托管 byte[] 分配，又天然突破 2 GB 单数组 32 位下标上限。
/// </summary>
public sealed class FastDelimitedTableData : ITableData {
	private const ulong EscapedQuoteFlag = 1UL << 63;
	internal const int PageShift = 14; // 每页 16384 行
	internal const int PageSize = 1 << PageShift;
	private const int PageMask = PageSize - 1;

	internal readonly struct ByteChunk {
		public readonly byte[]? Managed;
		public readonly MemoryMappedByteSource? Mapped;
		public readonly long MappedOffset;
		public readonly int Length;

		public ByteChunk(byte[] managed) {
			Managed = managed;
			Mapped = null;
			MappedOffset = 0;
			Length = managed.Length;
		}

		public ByteChunk(MemoryMappedByteSource mapped, long mappedOffset, int length) {
			Managed = null;
			Mapped = mapped;
			MappedOffset = mappedOffset;
			Length = length;
		}
	}

	public sealed class RowPage(int stride, int capacity) {
		public readonly int Stride = stride;
		public readonly int[] RowChunkIds = new int[capacity];
		public readonly int[] RowStartOffsets = new int[capacity];
		public readonly int[] RowByteLengths = new int[capacity];
		public readonly ulong[] Cells = new ulong[capacity * stride];
		public Dictionary<int, ulong[]>? Overflow;
		public int Count;
		public int MaxFieldCount;

		public int Capacity => RowChunkIds.Length;
	}

	/// <summary>
	/// 单次切片解析结果：ConsumedEnd 为最后一个完整行之后的字节位置（不完整的尾行留给下一块续接）。
	/// </summary>
	public readonly record struct ParseResult(List<RowPage> Pages, int ConsumedEnd, bool EndedInsideQuotes, int MaxFieldCount, int RowCount);

	private readonly Encoding _encoding;
	private readonly bool _isAsciiCompatible;
	private readonly byte _delimiterByte;
	private readonly SearchValues<byte> _unquotedScanValues;
	private readonly Lock _publishLock = new();
	private readonly List<MemoryMappedByteSource> _ownedMappings = [];

	private string[] _columnNames = [];
	private int _stride;
	private ByteChunk[] _chunks;
	private int _chunkCount;
	private RowPage[] _pages;
	private int _pageCount;
	private volatile int _rowCount;
	private volatile bool _isLoading;
	private volatile bool _isCompleted;
	private volatile bool _hasMemoryMapping;
	private bool _isDisposed;

	public string SheetName { get; }
	public int RowCount => _rowCount;
	public int ColumnCount => _columnNames.Length;
	public bool IsLoading => _isLoading;
	public bool IsCompleted => _isCompleted;
	public Encoding Encoding => _encoding;
	internal int Stride => _stride;
	internal bool IsMemoryMapped => _hasMemoryMapping;

	public event Action? RowsChanged;

	public FastDelimitedTableData(string sheetName, Encoding encoding, char delimiter) {
		SheetName = sheetName;
		_encoding = encoding;
		_isAsciiCompatible = encoding.IsSingleByte || encoding.CodePage is 65001 or 54936 or 936 or 932 or 949 or 950 or 20127;
		_delimiterByte = (byte)delimiter;
		_unquotedScanValues = SearchValues.Create([_delimiterByte, (byte)'\r', (byte)'\n']);
		_chunks = new ByteChunk[16];
		_pages = new RowPage[32];
		_isLoading = true;
	}

	/// <summary>
	/// 设置表头与页步长。步长取表头列数与首屏采样最大字段数的较大者，使绝大多数行无需走溢出表。
	/// </summary>
	public void SetHeader(string[] columnNames, int stride) {
		_stride = Math.Max(1, Math.Max(stride, columnNames.Length));
		if (columnNames.Length < _stride) {
			string[] expanded = new string[_stride];
			Array.Copy(columnNames, expanded, columnNames.Length);
			for (int i = columnNames.Length; i < _stride; i++) {
				expanded[i] = DefaultColumnName(i);
			}
			columnNames = expanded;
		}
		_columnNames = columnNames;
	}

	public static string DefaultColumnName(int index) => $"Column {index + 1}";

	internal bool TryAttachMemoryMapping(MemoryMappedByteSource source) {
		bool disposed;
		lock (_publishLock) {
			disposed = _isDisposed;
			if (!disposed) {
				_ownedMappings.Add(source);
				_hasMemoryMapping = true;
			}
		}
		if (disposed) {
			source.Dispose();
			return false;
		}
		return true;
	}

	public int RegisterChunk(byte[] chunk) {
		return RegisterChunkCore(new ByteChunk(chunk));
	}

	internal int RegisterMappedChunk(MemoryMappedByteSource source, long fileOffset, int length) {
		return RegisterChunkCore(new ByteChunk(source, fileOffset, length));
	}

	private int RegisterChunkCore(ByteChunk chunk) {
		lock (_publishLock) {
			if (_isDisposed) {
				return -1;
			}
			if (_chunkCount == _chunks.Length) {
				ByteChunk[] next = new ByteChunk[_chunks.Length * 2];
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
	/// 撤销最后注册但未产生任何行的块（单行超长时避免持有无用的大缓冲区）。
	/// </summary>
	public void UnregisterChunk(int chunkId) {
		lock (_publishLock) {
			if (chunkId == _chunkCount - 1) {
				_chunks[chunkId] = default;
				_chunkCount--;
			}
		}
	}

	/// <summary>
	/// 用全量解析结果原子替换现有页（会把任意容量的输入页重新规整为严格满页，保证 row &gt;&gt; PageShift 的 O(1) 寻址正确）。
	/// </summary>
	public void ReplacePagesAndPublish(IReadOnlyList<RowPage> newPages, bool notify = true) {
		lock (_publishLock) {
			_pages = new RowPage[Math.Max(32, newPages.Count * 2)];
			_pageCount = 0;
			_rowCount = 0;
			AppendCore(newPages);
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
			AppendCore(pagesToAppend);
		}
		if (notify) {
			RowsChanged?.Invoke();
		}
	}

	private void AppendCore(IReadOnlyList<RowPage> pagesToAppend) {
		int stride = _stride;
		int addedRows = 0;
		int maxFields = _columnNames.Length;

		for (int p = 0; p < pagesToAppend.Count; p++) {
			RowPage incoming = pagesToAppend[p];
			if (incoming.MaxFieldCount > maxFields) {
				maxFields = incoming.MaxFieldCount;
			}
			if (incoming.Count == 0) {
				continue;
			}

			int srcIdx = 0;
			// 先把上一页未满的尾巴填满，保证除最后一页外每页严格等于 PageSize，使随机访问保持 O(1) 位运算索引
			if (_pageCount > 0 && _pages[_pageCount - 1].Count < PageSize) {
				RowPage tail = _pages[_pageCount - 1];
				int copyRows = Math.Min(PageSize - tail.Count, incoming.Count);
				CopyRows(incoming, 0, tail, tail.Count, copyRows, stride);
				tail.Count += copyRows;
				addedRows += copyRows;
				srcIdx += copyRows;
			}

			if (srcIdx < incoming.Count) {
				int rem = incoming.Count - srcIdx;
				RowPage newPage;
				if (srcIdx == 0 && incoming.Capacity == PageSize) {
					newPage = incoming;
				} else {
					newPage = new RowPage(stride, PageSize);
					CopyRows(incoming, srcIdx, newPage, 0, rem, stride);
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

		if (maxFields > _columnNames.Length) {
			string[] grown = new string[maxFields];
			Array.Copy(_columnNames, grown, _columnNames.Length);
			for (int i = _columnNames.Length; i < maxFields; i++) {
				grown[i] = DefaultColumnName(i);
			}
			_columnNames = grown;
		}

		_rowCount += addedRows;
	}

	private static void CopyRows(RowPage src, int srcRow, RowPage dst, int dstRow, int rows, int stride) {
		Array.Copy(src.RowChunkIds, srcRow, dst.RowChunkIds, dstRow, rows);
		Array.Copy(src.RowStartOffsets, srcRow, dst.RowStartOffsets, dstRow, rows);
		Array.Copy(src.RowByteLengths, srcRow, dst.RowByteLengths, dstRow, rows);
		Array.Copy(src.Cells, srcRow * stride, dst.Cells, dstRow * stride, rows * stride);
		if (src.Overflow is { Count: > 0 }) {
			foreach (KeyValuePair<int, ulong[]> kv in src.Overflow) {
				if (kv.Key >= srcRow && kv.Key < srcRow + rows) {
					dst.Overflow ??= [];
					dst.Overflow[dstRow + (kv.Key - srcRow)] = kv.Value;
				}
			}
		}
		if (src.MaxFieldCount > dst.MaxFieldCount) {
			dst.MaxFieldCount = src.MaxFieldCount;
		}
	}

	/// <summary>
	/// 尾随模式：移除最后一行（该行在上次读取时尚未写完换行符，需要随新数据一起重新解析）。
	/// </summary>
	public void RemoveLastRow() {
		lock (_publishLock) {
			if (_rowCount <= 0 || _pageCount <= 0) {
				return;
			}
			RowPage tail = _pages[_pageCount - 1];
			tail.Count--;
			tail.Overflow?.Remove(tail.Count);
			Array.Clear(tail.Cells, tail.Count * tail.Stride, tail.Stride);
			if (tail.Count == 0) {
				_pageCount--;
				_pages[_pageCount] = null!;
			}
			_rowCount--;
		}
	}

	public void MarkCompleted(bool completed = true) {
		_isLoading = false;
		_isCompleted = completed;
		RowsChanged?.Invoke();
	}

	public void MarkLoading() {
		_isLoading = true;
		_isCompleted = false;
	}

	public string GetColumnName(int index) {
		string[] cols = _columnNames;
		return (uint)index < (uint)cols.Length ? cols[index] : string.Empty;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private bool TryGetPacked(int row, int column, out ulong packed, out ByteChunk chunk) {
		packed = 0;
		chunk = default;
		if ((uint)row >= (uint)_rowCount || column < 0) {
			return false;
		}

		RowPage[] pages = _pages;
		int pageIndex = row >> PageShift;
		int rowInPage = row & PageMask;
		if ((uint)pageIndex >= (uint)pages.Length) {
			return false;
		}

		RowPage? page = pages[pageIndex];
		if (page is null || rowInPage >= page.Count) {
			return false;
		}

		int stride = page.Stride;
		if (column < stride) {
			packed = page.Cells[(rowInPage * stride) + column];
		} else {
			Dictionary<int, ulong[]>? overflow = page.Overflow;
			if (overflow is null || !overflow.TryGetValue(rowInPage, out ulong[]? extra)) {
				return false;
			}
			int extraIdx = column - stride;
			if ((uint)extraIdx >= (uint)extra.Length) {
				return false;
			}
			packed = extra[extraIdx];
		}

		if (((packed >> 32) & 0x7FFFFFFFUL) == 0) {
			return false;
		}
		ByteChunk[] chunks = _chunks;
		int chunkId = page.RowChunkIds[rowInPage];
		if ((uint)chunkId >= (uint)chunks.Length) {
			return false;
		}
		chunk = chunks[chunkId];
		return chunk.Length > 0;
	}

	public string GetCellText(int row, int column) {
		if (!TryGetPacked(row, column, out ulong packed, out ByteChunk chunk)) {
			return string.Empty;
		}
		int length = (int)((packed >> 32) & 0x7FFFFFFFUL);
		int start = (int)(packed & 0xFFFFFFFFUL);
		if (start < 0 || (long)start + length > chunk.Length) {
			return string.Empty;
		}

		string decoded;
		if (chunk.Managed is byte[] managed) {
			decoded = _encoding.GetString(managed, start, length);
		} else if (chunk.Mapped is MemoryMappedByteSource mapped) {
			if (!mapped.TryAcquireSlice(chunk.MappedOffset + start, length, out ReadOnlySpan<byte> span, out int stripe)) {
				return string.Empty;
			}
			try {
				decoded = _encoding.GetString(span);
			} finally {
				mapped.ReleaseSlice(stripe);
			}
		} else {
			return string.Empty;
		}

		if ((packed & EscapedQuoteFlag) != 0) {
			return decoded.Replace("\"\"", "\"");
		}
		return decoded;
	}

	/// <summary>
	/// 零分配数值解析：ASCII 兼容编码下直接在原始字节（含只读内存映射页）上用 Utf8Parser 解析，避免为排序 / 统计创建千万个临时字符串。
	/// </summary>
	public bool TryGetCellNumber(int row, int column, out double value) {
		value = 0;
		if (!TryGetPacked(row, column, out ulong packed, out ByteChunk chunk)) {
			return false;
		}
		int length = (int)((packed >> 32) & 0x7FFFFFFFUL);
		int start = (int)(packed & 0xFFFFFFFFUL);
		if (start < 0 || (long)start + length > chunk.Length) {
			return false;
		}

		if (_isAsciiCompatible && (packed & EscapedQuoteFlag) == 0) {
			if (chunk.Managed is byte[] managed) {
				if (TryParseAsciiNumberSpan(managed.AsSpan(start, length), out value, out bool definitiveResult)) {
					return definitiveResult;
				}
			} else if (chunk.Mapped is MemoryMappedByteSource mapped) {
				if (!mapped.TryAcquireSlice(chunk.MappedOffset + start, length, out ReadOnlySpan<byte> mappedSpan, out int stripe)) {
					return false;
				}
				bool handled;
				bool definitive;
				try {
					handled = TryParseAsciiNumberSpan(mappedSpan, out value, out definitive);
				} finally {
					mapped.ReleaseSlice(stripe);
				}
				if (handled) {
					return definitive;
				}
			}
		}
		return CellValueParser.TryParseNumber(GetCellText(row, column), out value);
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static bool TryParseAsciiNumberSpan(ReadOnlySpan<byte> rawSpan, out double value, out bool result) {
		value = 0;
		ReadOnlySpan<byte> span = rawSpan.Trim((byte)' ');
		if (span.IsEmpty) {
			result = false;
			return true;
		}
		if (Utf8Parser.TryParse(span, out value, out int consumed) && consumed == span.Length) {
			result = double.IsFinite(value);
			return true;
		}
		if (span.IndexOfAnyExceptInRange((byte)0x20, (byte)0x7E) >= 0) {
			result = false;
			return true;
		}
		result = false;
		return false;
	}

	/// <summary>
	/// 构建整行字节级搜索预筛器：保证零漏检（返回 false 的行一定不含关键词），命中行再逐格解码精确比较。
	/// </summary>
	public Func<int, bool>? CreateRowPrefilter(string query, bool matchCase) {
		if (string.IsNullOrEmpty(query) || query.Contains('"') || (!_isAsciiCompatible && _encoding.CodePage != 65001)) {
			return null;
		}

		byte[]? required = null;
		if (matchCase) {
			required = _encoding.GetBytes(query);
		} else {
			string caseless = LongestCaselessRun(query);
			if (caseless.Length > 0 && (caseless.Length >= 2 || caseless[0] > 127)) {
				required = _encoding.GetBytes(caseless);
			}
		}

		if (required is { Length: > 0 }) {
			byte[] pattern = required;
			return row => RowMatchesExactBytes(row, pattern);
		}

		if (!IsPureAscii(query)) {
			return null;
		}

		byte[] lower = new byte[query.Length];
		byte[] upper = new byte[query.Length];
		for (int i = 0; i < query.Length; i++) {
			lower[i] = (byte)char.ToLowerInvariant(query[i]);
			upper[i] = (byte)char.ToUpperInvariant(query[i]);
		}
		SearchValues<byte> first = lower[0] == upper[0] ? SearchValues.Create([lower[0]]) : SearchValues.Create([lower[0], upper[0]]);
		return row => RowMatchesAsciiIgnoreCase(row, first, lower, upper);
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private bool TryGetRowLocation(int row, out ByteChunk chunk, out int start, out int len) {
		chunk = default;
		start = 0;
		len = 0;
		if ((uint)row >= (uint)_rowCount) {
			return false;
		}
		RowPage[] pages = _pages;
		int pageIndex = row >> PageShift;
		if ((uint)pageIndex >= (uint)pages.Length) {
			return false;
		}
		RowPage? page = pages[pageIndex];
		int rowInPage = row & PageMask;
		if (page is null || rowInPage >= page.Count) {
			return false;
		}
		ByteChunk[] chunks = _chunks;
		int chunkId = page.RowChunkIds[rowInPage];
		if ((uint)chunkId >= (uint)chunks.Length) {
			return false;
		}
		chunk = chunks[chunkId];
		start = page.RowStartOffsets[rowInPage];
		len = page.RowByteLengths[rowInPage];
		return start >= 0 && len > 0 && (long)start + len <= chunk.Length;
	}

	private bool RowMatchesExactBytes(int row, byte[] pattern) {
		if (!TryGetRowLocation(row, out ByteChunk chunk, out int start, out int len)) {
			return true;
		}
		if (chunk.Managed is byte[] managed) {
			return managed.AsSpan(start, len).IndexOf(pattern) >= 0;
		}
		if (chunk.Mapped is MemoryMappedByteSource mapped) {
			if (!mapped.TryAcquireSlice(chunk.MappedOffset + start, len, out ReadOnlySpan<byte> span, out int stripe)) {
				return false;
			}
			try {
				return span.IndexOf(pattern) >= 0;
			} finally {
				mapped.ReleaseSlice(stripe);
			}
		}
		return true;
	}

	private bool RowMatchesAsciiIgnoreCase(int row, SearchValues<byte> first, byte[] lower, byte[] upper) {
		if (!TryGetRowLocation(row, out ByteChunk chunk, out int start, out int len)) {
			return true;
		}
		if (chunk.Managed is byte[] managed) {
			return RowContainsAsciiIgnoreCase(managed.AsSpan(start, len), first, lower, upper);
		}
		if (chunk.Mapped is MemoryMappedByteSource mapped) {
			if (!mapped.TryAcquireSlice(chunk.MappedOffset + start, len, out ReadOnlySpan<byte> span, out int stripe)) {
				return false;
			}
			try {
				return RowContainsAsciiIgnoreCase(span, first, lower, upper);
			} finally {
				mapped.ReleaseSlice(stripe);
			}
		}
		return true;
	}

	private static string LongestCaselessRun(string s) {
		int bestStart = 0;
		int bestLen = 0;
		int curStart = 0;
		for (int i = 0; i <= s.Length; i++) {
			bool caseless = i < s.Length && s[i] != '"' && char.ToUpperInvariant(s[i]) == s[i] && char.ToLowerInvariant(s[i]) == s[i];
			if (!caseless) {
				int len = i - curStart;
				if (len > bestLen) {
					bestLen = len;
					bestStart = curStart;
				}
				curStart = i + 1;
			}
		}
		return bestLen > 0 ? s.Substring(bestStart, bestLen) : string.Empty;
	}

	private static bool RowContainsAsciiIgnoreCase(ReadOnlySpan<byte> s, SearchValues<byte> first, byte[] lower, byte[] upper) {
		int patLen = lower.Length;
		while (s.Length >= patLen) {
			int idx = s.IndexOfAny(first);
			if (idx < 0 || s.Length - idx < patLen) {
				return false;
			}
			bool match = true;
			for (int k = 1; k < patLen; k++) {
				byte b = s[idx + k];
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

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static ulong PackCell(int start, int length, bool hasEscapedQuote) {
		ulong packed = ((uint)start) | (((ulong)(uint)length) << 32);
		if (hasEscapedQuote) {
			packed |= EscapedQuoteFlag;
		}
		return packed;
	}

	/// <summary>
	/// 解析第一行，返回字段文本数组及下一行在缓冲区中的起始字节位置。空表头自动补为 Column N。
	/// </summary>
	public static (string[] Fields, int NextOffset) ParseHeaderRow(ReadOnlySpan<byte> span, Encoding encoding, byte delimiterByte) {
		List<string> headers = new(32);
		int pos = 0;
		int len = span.Length;

		if (len == 0) {
			return ([], 0);
		}

		while (pos <= len) {
			if (pos == len) {
				headers.Add(string.Empty);
				break;
			}

			int cursor;
			if (span[pos] == (byte)'"') {
				int contentStart = pos + 1;
				cursor = contentStart;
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

				string raw = encoding.GetString(span[contentStart..contentEnd]);
				if (hasEscaped) {
					raw = raw.Replace("\"\"", "\"");
				}
				headers.Add(raw.Trim());

				while (cursor < len && span[cursor] != delimiterByte && span[cursor] != (byte)'\r' && span[cursor] != (byte)'\n') {
					cursor++;
				}
			} else {
				int start = pos;
				cursor = pos;
				while (cursor < len && span[cursor] != delimiterByte && span[cursor] != (byte)'\r' && span[cursor] != (byte)'\n') {
					cursor++;
				}
				headers.Add(encoding.GetString(span[start..cursor]).Trim());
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
		}

		string[] result = [.. headers];
		for (int i = 0; i < result.Length; i++) {
			if (string.IsNullOrWhiteSpace(result[i])) {
				result[i] = DefaultColumnName(i);
			}
		}
		return (result, pos);
	}

	public ParseResult ParseChunkSlice(int chunkId, byte[] chunk, int sliceStart, int sliceEnd, bool allowIncompleteTail, int firstPageCapacity = PageSize) {
		return ParseChunkSlice(chunkId, chunk.AsSpan(0, sliceEnd), sliceStart, sliceEnd, allowIncompleteTail, firstPageCapacity);
	}

	/// <summary>
	/// SIMD 加速 RFC 4180 数据区块解析器（可直接在托管数组或只读内存映射 Span 上无锁多核并行运行）。
	/// allowIncompleteTail 为 true 时，末尾未以换行结束的行（包括以 \r 结尾、可能紧跟 \n 的行）不提交，
	/// 由 ConsumedEnd 告知调用方从哪里续接，彻底摆脱依赖引号奇偶性猜测块边界。
	/// </summary>
	public ParseResult ParseChunkSlice(
		int chunkId,
		ReadOnlySpan<byte> chunkSpan,
		int sliceStart,
		int sliceEnd,
		bool allowIncompleteTail,
		int firstPageCapacity = PageSize,
		CancellationToken token = default
	) {
		List<RowPage> pages = [];
		int stride = _stride;
		if (stride <= 0 || sliceStart >= sliceEnd || sliceEnd > chunkSpan.Length) {
			return new ParseResult(pages, sliceStart, false, 0, 0);
		}

		byte delimiter = _delimiterByte;
		SearchValues<byte> unquotedStops = _unquotedScanValues;
		ReadOnlySpan<byte> buffer = chunkSpan[..sliceEnd];

		RowPage currentPage = new(stride, Math.Clamp(firstPageCapacity, 64, PageSize));
		pages.Add(currentPage);

		int pos = sliceStart;
		int consumedEnd = sliceStart;
		bool endedInsideQuotes = false;
		int maxFields = 0;
		int totalRows = 0;
		List<ulong>? overflowScratch = null;

		while (pos < sliceEnd) {
			if ((totalRows & 1023) == 0 && token.IsCancellationRequested) {
				break;
			}

			// 跳过文件末尾纯空行
			if (pos == sliceEnd - 1 && (buffer[pos] == (byte)'\r' || buffer[pos] == (byte)'\n')) {
				if (!allowIncompleteTail || buffer[pos] == (byte)'\n') {
					consumedEnd = sliceEnd;
				}
				break;
			}

			if (currentPage.Count == currentPage.Capacity) {
				currentPage = new RowPage(stride, PageSize);
				pages.Add(currentPage);
			}

			int rowSlot = currentPage.Count;
			int cellBase = rowSlot * stride;
			int rowStartOffset = pos;
			int col = 0;
			bool terminatedByNewline = false;
			bool quoteRanToEnd = false;
			overflowScratch?.Clear();

			while (true) {
				if (pos >= sliceEnd) {
					break;
				}

				byte first = buffer[pos];
				if (first == (byte)'"') {
					int contentStart = pos + 1;
					int cursor = contentStart;
					bool hasEscaped = false;
					int contentEnd = sliceEnd;
					bool closed = false;

					while (cursor < sliceEnd) {
						int qRel = buffer[cursor..].IndexOf((byte)'"');
						if (qRel < 0) {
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
							closed = true;
							break;
						}
					}

					if (!closed) {
						quoteRanToEnd = true;
						contentEnd = sliceEnd;
					}

					WriteCell(currentPage, cellBase, stride, col, PackCell(contentStart, contentEnd - contentStart, hasEscaped), ref overflowScratch);
					col++;

					if (cursor >= sliceEnd) {
						pos = sliceEnd;
						break;
					}
					if (buffer[cursor] == delimiter) {
						pos = cursor + 1;
						if (pos >= sliceEnd) {
							WriteCell(currentPage, cellBase, stride, col, 0UL, ref overflowScratch);
							col++;
							break;
						}
						continue;
					}
					if (buffer[cursor] is (byte)'\r' or (byte)'\n') {
						pos = AdvanceNewline(buffer, cursor);
						terminatedByNewline = true;
						break;
					}

					// 容错：闭合引号后跟了空白或其他字符，扫到下一个分隔符或换行符
					int stopRel = buffer[cursor..].IndexOfAny(unquotedStops);
					if (stopRel < 0) {
						pos = sliceEnd;
						break;
					}
					int stopPos = cursor + stopRel;
					if (buffer[stopPos] == delimiter) {
						pos = stopPos + 1;
						continue;
					}
					pos = AdvanceNewline(buffer, stopPos);
					terminatedByNewline = true;
					break;
				} else {
					// 普通非引号字段：直接用硬件 SIMD SearchValues 一步跨过整格内容
					int stopRel = buffer[pos..].IndexOfAny(unquotedStops);
					if (stopRel < 0) {
						WriteCell(currentPage, cellBase, stride, col, PackCell(pos, sliceEnd - pos, false), ref overflowScratch);
						col++;
						pos = sliceEnd;
						break;
					}

					int stopPos = pos + stopRel;
					WriteCell(currentPage, cellBase, stride, col, PackCell(pos, stopRel, false), ref overflowScratch);
					col++;

					if (buffer[stopPos] == delimiter) {
						pos = stopPos + 1;
						if (pos >= sliceEnd) {
							WriteCell(currentPage, cellBase, stride, col, 0UL, ref overflowScratch);
							col++;
							break;
						}
						if (buffer[pos] is (byte)'\r' or (byte)'\n') {
							// 行尾恰好以分隔符结束（如 "a,b,\r\n"），补一格空列并收尾
							WriteCell(currentPage, cellBase, stride, col, 0UL, ref overflowScratch);
							col++;
							pos = AdvanceNewline(buffer, pos);
							terminatedByNewline = true;
							break;
						}
						continue;
					}
					pos = AdvanceNewline(buffer, stopPos);
					terminatedByNewline = true;
					break;
				}
			}

			// \r 恰好是切片最后一个字节时，后面可能紧跟属于本行的 \n，视为未完成
			bool endsWithLoneCr = terminatedByNewline && pos == sliceEnd && buffer[sliceEnd - 1] == (byte)'\r';
			bool incomplete = !terminatedByNewline || endsWithLoneCr;
			if (allowIncompleteTail && incomplete) {
				// 回滚本行写入的单元格，留给下一块续接
				Array.Clear(currentPage.Cells, cellBase, stride);
				break;
			}
			if (quoteRanToEnd) {
				endedInsideQuotes = true;
			}

			if (overflowScratch is { Count: > 0 }) {
				currentPage.Overflow ??= [];
				currentPage.Overflow[rowSlot] = [.. overflowScratch];
			}
			if (col > currentPage.MaxFieldCount) {
				currentPage.MaxFieldCount = col;
			}
			if (col > maxFields) {
				maxFields = col;
			}

			currentPage.RowChunkIds[rowSlot] = chunkId;
			currentPage.RowStartOffsets[rowSlot] = rowStartOffset;
			currentPage.RowByteLengths[rowSlot] = Math.Max(0, pos - rowStartOffset);
			currentPage.Count++;
			totalRows++;
			consumedEnd = pos;
		}

		if (pages[^1].Count == 0) {
			pages.RemoveAt(pages.Count - 1);
		}
		return new ParseResult(pages, consumedEnd, endedInsideQuotes, maxFields, totalRows);
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static void WriteCell(RowPage page, int cellBase, int stride, int col, ulong packed, ref List<ulong>? overflowScratch) {
		if (col < stride) {
			page.Cells[cellBase + col] = packed;
			return;
		}
		overflowScratch ??= new List<ulong>(4);
		overflowScratch.Add(packed);
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static int AdvanceNewline(ReadOnlySpan<byte> span, int newlinePos) {
		if (newlinePos < span.Length && span[newlinePos] == (byte)'\r') {
			return (newlinePos + 1 < span.Length && span[newlinePos + 1] == (byte)'\n')
				? newlinePos + 2
				: newlinePos + 1;
		}
		return Math.Min(span.Length, newlinePos + 1);
	}

	public void Dispose() {
		MemoryMappedByteSource[] mappings;
		lock (_publishLock) {
			_isDisposed = true;
			_chunks = [];
			_pages = [];
			_chunkCount = 0;
			_pageCount = 0;
			_rowCount = 0;
			_hasMemoryMapping = false;
			mappings = _ownedMappings.Count > 0 ? [.. _ownedMappings] : [];
			_ownedMappings.Clear();
		}

		for (int i = 0; i < mappings.Length; i++) {
			mappings[i].Dispose();
		}
	}
}

/// <summary>
/// 文本 → 数值的统一宽松解析（支持千分位、首尾空白、百分号与货币符号前缀）。
/// </summary>
public static class CellValueParser {
	public static bool TryParseNumber(string text, out double value) {
		value = 0;
		if (string.IsNullOrWhiteSpace(text)) {
			return false;
		}
		ReadOnlySpan<char> span = text.AsSpan().Trim();
		bool percent = false;
		if (span.Length > 1 && span[^1] == '%') {
			percent = true;
			span = span[..^1];
		}
		if (span.Length > 1 && span[0] is '$' or '¥' or '€' or '£') {
			span = span[1..];
		}
		if (double.TryParse(span, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value) && double.IsFinite(value)) {
			if (percent) {
				value /= 100.0;
			}
			return true;
		}
		return false;
	}
}
