using System.Buffers;
using System.IO;
using System.Text;
using System.Text.Unicode;

namespace SimpleExcelViewer.Models;

public readonly record struct DelimitedFormatInfo(
	Encoding Encoding,
	int BomLength,
	char Delimiter,
	string EncodingDisplayName,
	string DelimiterDisplayName
);

public static class TextEncodingDetector {
	private static readonly char[] CandidateDelimiters = [',', '\t', ';', '|'];
	private static IReadOnlyList<Encoding>? s_commonEncodings;

	public static DelimitedFormatInfo Detect(ReadOnlySpan<byte> sample, string fileExtension, Encoding? forcedEncoding = null, char? forcedDelimiter = null) {
		(Encoding encoding, int bomLength, string encodingName) = DetectEncoding(sample);
		if (forcedEncoding is not null) {
			int forcedBom = GetBomLength(sample, forcedEncoding);
			encoding = forcedEncoding;
			bomLength = forcedBom;
			encodingName = GetDisplayName(forcedEncoding);
		}

		ReadOnlySpan<byte> payload = sample.Length > bomLength ? sample[bomLength..] : ReadOnlySpan<byte>.Empty;
		// 取前 32KB 解码为文本用于嗅探分隔符
		int decodeBytes = Math.Min(payload.Length, 32 * 1024);
		decodeBytes = TrimIncompleteTrailingBytes(payload[..decodeBytes], encoding);
		string sampleText = decodeBytes > 0 ? encoding.GetString(payload[..decodeBytes]) : string.Empty;

		char delimiter = forcedDelimiter ?? DetectDelimiter(sampleText, fileExtension);
		string delimiterDisplay = delimiter switch {
			',' => "Comma (,)",
			'\t' => "Tab (\\t)",
			';' => "Semicolon (;)",
			'|' => "Pipe (|)",
			_ => delimiter.ToString(),
		};

		return new DelimitedFormatInfo(encoding, bomLength, delimiter, encodingName, delimiterDisplay);
	}

	/// <summary>
	/// 手动指定编码时，仅当文件开头确实是该编码的 BOM 才跳过 BOM 字节。
	/// </summary>
	private static int GetBomLength(ReadOnlySpan<byte> sample, Encoding encoding) {
		ReadOnlySpan<byte> preamble = encoding.Preamble;
		if (preamble.IsEmpty && encoding.CodePage == 65001) {
			preamble = [0xEF, 0xBB, 0xBF];
		}
		return !preamble.IsEmpty && sample.StartsWith(preamble) ? preamble.Length : 0;
	}

	public static string GetDisplayName(Encoding encoding) {
		return encoding.CodePage switch {
			65001 => "UTF-8",
			1200 => "UTF-16 LE",
			1201 => "UTF-16 BE",
			12000 => "UTF-32 LE",
			12001 => "UTF-32 BE",
			54936 => "GB18030 / GBK",
			936 => "GBK",
			932 => "Shift-JIS",
			950 => "Big5",
			949 => "EUC-KR",
			1252 => "Windows-1252",
			1251 => "Windows-1251",
			1250 => "Windows-1250",
			28591 => "ISO-8859-1",
			_ => encoding.WebName.ToUpperInvariant(),
		};
	}

	/// <summary>
	/// 供“重新打开为指定编码”菜单使用的常用编码列表。
	/// </summary>
	public static IReadOnlyList<Encoding> CommonEncodings => s_commonEncodings ??= [
		new UTF8Encoding(false),
		Encoding.GetEncoding(54936),
		Encoding.GetEncoding(950),
		Encoding.GetEncoding(932),
		Encoding.GetEncoding(949),
		Encoding.GetEncoding(1252),
		Encoding.GetEncoding(1251),
		Encoding.GetEncoding(1250),
		Encoding.Unicode,
		Encoding.BigEndianUnicode,
	];

	private static (Encoding Encoding, int BomLength, string DisplayName) DetectEncoding(ReadOnlySpan<byte> sample) {
		if (sample.Length >= 3 && sample[0] == 0xEF && sample[1] == 0xBB && sample[2] == 0xBF) {
			return (new UTF8Encoding(false), 3, "UTF-8 (BOM)");
		}
		if (sample.Length >= 4 && sample[0] == 0xFF && sample[1] == 0xFE && sample[2] == 0x00 && sample[3] == 0x00) {
			return (new UTF32Encoding(false, false), 4, "UTF-32 LE");
		}
		if (sample.Length >= 4 && sample[0] == 0x00 && sample[1] == 0x00 && sample[2] == 0xFE && sample[3] == 0xFF) {
			return (new UTF32Encoding(true, false), 4, "UTF-32 BE");
		}
		if (sample.Length >= 2 && sample[0] == 0xFF && sample[1] == 0xFE) {
			return (Encoding.Unicode, 2, "UTF-16 LE");
		}
		if (sample.Length >= 2 && sample[0] == 0xFE && sample[1] == 0xFF) {
			return (Encoding.BigEndianUnicode, 2, "UTF-16 BE");
		}

		if (sample.IsEmpty) {
			return (new UTF8Encoding(false), 0, "UTF-8");
		}

		// 检查无 BOM 的 UTF-16（大量的奇偶位 0x00 字节）
		int checkLen = Math.Min(sample.Length, 4096);
		int evenZeros = 0;
		int oddZeros = 0;
		for (int i = 0; i + 1 < checkLen; i += 2) {
			if (sample[i] == 0) {
				evenZeros++;
			}
			if (sample[i + 1] == 0) {
				oddZeros++;
			}
		}
		int pairs = checkLen / 2;
		if (pairs >= 8) {
			if (oddZeros > pairs / 2 && evenZeros < pairs / 10) {
				return (Encoding.Unicode, 0, "UTF-16 LE");
			}
			if (evenZeros > pairs / 2 && oddZeros < pairs / 10) {
				return (Encoding.BigEndianUnicode, 0, "UTF-16 BE");
			}
		}

		// SIMD 验证 UTF-8 合法性（截除采样缓冲区末尾可能被截断的最后一个多字节字符）
		ReadOnlySpan<byte> validCheckSpan = TrimIncompleteUtf8Tail(sample);
		if (Utf8.IsValid(validCheckSpan)) {
			return (new UTF8Encoding(false), 0, "UTF-8");
		}

		Encoding legacy = DetectLegacyEncoding(validCheckSpan);
		return (legacy, 0, GetDisplayName(legacy));
	}

	/// <summary>
	/// 非 UTF-8 文本的多候选打分：逐个用替换回退解码，统计非法序列（U+FFFD）占比。
	/// 双字节编码的非法序列极具区分度（西欧单字节文本按 GB18030 解码时 "é," 这类组合必然出错），
	/// 同分时优先系统 ANSI 代码页，单字节编码（永远合法）作为最终兜底。
	/// </summary>
	private static Encoding DetectLegacyEncoding(ReadOnlySpan<byte> sample) {
		ReadOnlySpan<byte> probe = sample.Length > 64 * 1024 ? sample[..(64 * 1024)] : sample;
		int systemAnsi = GetSystemAnsiCodePage();

		List<int> candidates = [];
		if (systemAnsi is 936 or 54936 or 932 or 949 or 950) {
			candidates.Add(systemAnsi == 936 ? 54936 : systemAnsi);
		}
		foreach (int cp in (int[])[54936, 932, 950, 949]) {
			if (!candidates.Contains(cp)) {
				candidates.Add(cp);
			}
		}

		int highBytes = 0;
		foreach (byte b in probe) {
			if (b >= 0x80) {
				highBytes++;
			}
		}

		Encoding? best = null;
		double bestErrorRatio = double.MaxValue;
		foreach (int cp in candidates) {
			Encoding enc = Encoding.GetEncoding(cp, EncoderFallback.ReplacementFallback, new DecoderReplacementFallback("\uFFFD"));
			int usable = TrimIncompleteTrailingBytes(probe, enc);
			string text = enc.GetString(probe[..usable]);
			int errors = text.AsSpan().Count('\uFFFD');
			double ratio = highBytes == 0 ? 0 : (double)errors / highBytes;
			if (ratio < bestErrorRatio) {
				bestErrorRatio = ratio;
				best = Encoding.GetEncoding(cp);
			}
		}

		// 双字节编码基本零错误才采信，否则判定为单字节西文编码
		if (best is not null && bestErrorRatio <= 0.002) {
			return best;
		}
		int singleByte = systemAnsi is 1250 or 1251 or 1252 or 1253 or 1254 or 1255 or 1256 or 1257 or 1258 ? systemAnsi : 1252;
		return Encoding.GetEncoding(singleByte);
	}

	private static int GetSystemAnsiCodePage() {
		try {
			return System.Globalization.CultureInfo.InstalledUICulture.TextInfo.ANSICodePage;
		} catch {
			return 1252;
		}
	}

	private static ReadOnlySpan<byte> TrimIncompleteUtf8Tail(ReadOnlySpan<byte> span) {
		if (span.Length < 4) {
			return span;
		}

		// 从末尾最多回看 3 个字节，若处于未完结的 UTF-8 多字节序列中则裁掉尾巴再测
		int i = span.Length - 1;
		int continuationCount = 0;
		while (i >= 0 && continuationCount < 3 && (span[i] & 0xC0) == 0x80) {
			continuationCount++;
			i--;
		}

		if (i >= 0 && span[i] >= 0xC0) {
			byte lead = span[i];
			int expectedTotal = lead switch {
				>= 0xF0 => 4,
				>= 0xE0 => 3,
				>= 0xC0 => 2,
				_ => 1,
			};
			int actualBytes = continuationCount + 1;
			if (actualBytes < expectedTotal) {
				return span[..i];
			}
		}

		return span;
	}

	private static int TrimIncompleteTrailingBytes(ReadOnlySpan<byte> span, Encoding encoding) {
		if (span.IsEmpty) {
			return 0;
		}
		if (encoding.CodePage is 1200 or 1201) {
			return span.Length & ~1;
		}
		if (encoding.CodePage is 12000 or 12001) {
			return span.Length & ~3;
		}
		if (encoding.IsSingleByte) {
			return span.Length;
		}
		if (encoding.CodePage == 65001) {
			return TrimIncompleteUtf8Tail(span).Length;
		}
		// GB18030 末尾若停在单字节高字节，最多裁掉 1 字节用于分隔符嗅探
		if (span[^1] >= 0x81) {
			return span.Length - 1;
		}
		return span.Length;
	}

	private static char DetectDelimiter(string sampleText, string fileExtension) {
		if (string.IsNullOrEmpty(sampleText)) {
			return fileExtension.Equals(".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : ',';
		}

		// 提取前 25 行（感知双引号包裹，不把跨行引号切断）
		List<string> lines = ExtractLogicalLines(sampleText, maxLines: 25);
		if (lines.Count == 0) {
			return ',';
		}

		if (fileExtension.Equals(".tsv", StringComparison.OrdinalIgnoreCase)) {
			int tabCountFirst = CountFieldsOutsideQuotes(lines[0], '\t');
			if (tabCountFirst > 1) {
				return '\t';
			}
		}

		char bestChar = fileExtension.Equals(".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : ',';
		double bestScore = -1;

		foreach (char candidate in CandidateDelimiters) {
			int headerFields = CountFieldsOutsideQuotes(lines[0], candidate);
			if (headerFields <= 1) {
				continue;
			}

			int consistentRows = 0;
			int nonTrivialRows = 0;
			int totalExtraFields = headerFields - 1;

			for (int i = 1; i < lines.Count; i++) {
				if (string.IsNullOrWhiteSpace(lines[i])) {
					continue;
				}
				nonTrivialRows++;
				int count = CountFieldsOutsideQuotes(lines[i], candidate);
				totalExtraFields += Math.Max(0, count - 1);
				if (count == headerFields) {
					consistentRows++;
				}
			}

			double consistencyRatio = nonTrivialRows > 0 ? (double)consistentRows / nonTrivialRows : 1.0;
			// 高度奖励列数一致且大于 1 列的分界符，相同得分下优先逗号和制表符
			double priorityBonus = candidate switch {
				',' => 0.05,
				'\t' => 0.04,
				';' => 0.02,
				_ => 0.0,
			};
			double score = (consistencyRatio * 100.0) + Math.Min(headerFields, 50) + (totalExtraFields * 0.01) + priorityBonus;
			if (score > bestScore) {
				bestScore = score;
				bestChar = candidate;
			}
		}

		return bestChar;
	}

	private static List<string> ExtractLogicalLines(string text, int maxLines) {
		List<string> result = new(maxLines);
		bool inQuotes = false;
		int lineStart = 0;

		for (int i = 0; i < text.Length && result.Count < maxLines; i++) {
			char ch = text[i];
			if (ch == '"') {
				if (inQuotes && i + 1 < text.Length && text[i + 1] == '"') {
					i++;
				} else if (inQuotes || i == lineStart || (i > 0 && CandidateDelimiters.Contains(text[i - 1]))) {
					inQuotes = !inQuotes;
				}
			} else if (!inQuotes && ch == '\n') {
				int end = i > lineStart && text[i - 1] == '\r' ? i - 1 : i;
				if (end > lineStart) {
					result.Add(text[lineStart..end]);
				}
				lineStart = i + 1;
			}
		}

		if (result.Count < maxLines && lineStart < text.Length) {
			int end = text.Length > lineStart && text[^1] == '\r' ? text.Length - 1 : text.Length;
			if (end > lineStart) {
				result.Add(text[lineStart..end]);
			}
		}

		return result;
	}

	private static int CountFieldsOutsideQuotes(string line, char delimiter) {
		int fields = 1;
		bool inQuotes = false;
		bool atFieldStart = true;

		for (int i = 0; i < line.Length; i++) {
			char ch = line[i];
			if (inQuotes) {
				if (ch == '"') {
					if (i + 1 < line.Length && line[i + 1] == '"') {
						i++;
					} else {
						inQuotes = false;
					}
				}
			} else {
				if (atFieldStart && ch == '"') {
					inQuotes = true;
					atFieldStart = false;
				} else if (ch == delimiter) {
					fields++;
					atFieldStart = true;
				} else if (ch is not ' ' and not '\t') {
					atFieldStart = false;
				}
			}
		}

		return fields;
	}
}