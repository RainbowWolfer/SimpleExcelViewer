using FastWpfGrid;
using System.IO;
using System.Text;

namespace SimpleExcelViewer.Models;

/// <summary>
/// 选区复制为多种文本格式（TSV / CSV / Markdown / JSON / SQL INSERT），以及把当前视图（含隐藏列、排序、过滤）流式导出为 CSV。
/// </summary>
public static class TableTextExporter {
	public static string BuildSelectionText(TableModel model, SelectionRect rect, CopyFormat format, bool includeHeaders) {
		int rowFrom = Math.Min(rect.RectFrom.Row, rect.RectTo.Row);
		int rowTo = Math.Max(rect.RectFrom.Row, rect.RectTo.Row);
		int colFrom = Math.Min(rect.RectFrom.Column, rect.RectTo.Column);
		int colTo = Math.Max(rect.RectFrom.Column, rect.RectTo.Column);

		List<string> headers = [];
		for (int c = colFrom; c <= colTo; c++) {
			headers.Add(model.IsTransposed ? model.GetColumnHeaderText(c) : model.GetPlainColumnName(model.CurrentColumnMap[Math.Clamp(c, 0, model.CurrentColumnMap.Count - 1)]));
		}

		StringBuilder sb = new();
		switch (format) {
			case CopyFormat.Csv:
				if (includeHeaders) {
					AppendCsvLine(sb, headers);
				}
				for (int r = rowFrom; r <= rowTo; r++) {
					AppendCsvLine(sb, RowValues(model, r, colFrom, colTo));
				}
				break;

			case CopyFormat.Markdown:
				sb.Append('|');
				foreach (string h in headers) {
					sb.Append(' ').Append(EscapeMarkdown(h)).Append(" |");
				}
				sb.AppendLine();
				sb.Append('|');
				foreach (string _ in headers) {
					sb.Append(" --- |");
				}
				sb.AppendLine();
				for (int r = rowFrom; r <= rowTo; r++) {
					sb.Append('|');
					foreach (string v in RowValues(model, r, colFrom, colTo)) {
						sb.Append(' ').Append(EscapeMarkdown(v)).Append(" |");
					}
					sb.AppendLine();
				}
				break;

			case CopyFormat.Json:
				sb.AppendLine("[");
				for (int r = rowFrom; r <= rowTo; r++) {
					sb.Append("  {");
					List<string> values = RowValues(model, r, colFrom, colTo);
					for (int i = 0; i < values.Count; i++) {
						if (i > 0) {
							sb.Append(", ");
						}
						sb.Append(JsonString(headers[i])).Append(": ").Append(JsonString(values[i]));
					}
					sb.Append(r < rowTo ? "}," : "}").AppendLine();
				}
				sb.Append(']');
				break;

			case CopyFormat.SqlInsert:
				string table = SqlIdentifier(string.IsNullOrWhiteSpace(model.Data.SheetName) ? "table1" : model.Data.SheetName);
				string columns = string.Join(", ", headers.Select(SqlIdentifier));
				for (int r = rowFrom; r <= rowTo; r++) {
					sb.Append("INSERT INTO ").Append(table).Append(" (").Append(columns).Append(") VALUES (");
					List<string> values = RowValues(model, r, colFrom, colTo);
					for (int i = 0; i < values.Count; i++) {
						if (i > 0) {
							sb.Append(", ");
						}
						sb.Append(SqlLiteral(values[i]));
					}
					sb.AppendLine(");");
				}
				break;

			default:
				if (includeHeaders) {
					sb.AppendLine(string.Join('\t', headers));
				}
				for (int r = rowFrom; r <= rowTo; r++) {
					sb.AppendLine(string.Join('\t', RowValues(model, r, colFrom, colTo)));
				}
				break;
		}
		return sb.ToString();
	}

	private static List<string> RowValues(TableModel model, int row, int colFrom, int colTo) {
		List<string> values = new(colTo - colFrom + 1);
		for (int c = colFrom; c <= colTo; c++) {
			values.Add(model.GetCellText(row, c));
		}
		return values;
	}

	/// <summary>
	/// 将视图（数据行顺序遵循排序 / 过滤，列遵循可见列与顺序）导出为 UTF-8 BOM CSV，便于 Excel 直接识别。
	/// </summary>
	public static void ExportViewToCsv(
		Interfaces.ITableData data,
		IReadOnlyList<int> columnMap,
		IReadOnlyList<int>? rowMap,
		string targetPath,
		IProgress<double>? progress,
		CancellationToken token
	) {
		using FileStream fs = new(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
		using StreamWriter writer = new(fs, new UTF8Encoding(true), 1 << 20);
		StringBuilder line = new(1024);
		List<string> cells = new(columnMap.Count);

		foreach (int c in columnMap) {
			cells.Add(data.GetColumnName(c));
		}
		AppendCsvLine(line, cells);
		writer.Write(line);

		int total = rowMap?.Count ?? data.RowCount;
		for (int i = 0; i < total; i++) {
			if ((i & 4095) == 0) {
				token.ThrowIfCancellationRequested();
				progress?.Report(total == 0 ? 1 : (double)i / total);
			}
			int dataRow = rowMap is null ? i : rowMap[i];
			cells.Clear();
			foreach (int c in columnMap) {
				cells.Add(data.GetCellText(dataRow, c));
			}
			line.Clear();
			AppendCsvLine(line, cells);
			writer.Write(line);
		}
		progress?.Report(1);
	}

	private static void AppendCsvLine(StringBuilder sb, IReadOnlyList<string> values) {
		for (int i = 0; i < values.Count; i++) {
			if (i > 0) {
				sb.Append(',');
			}
			string v = values[i];
			if (v.AsSpan().IndexOfAny(",\"\r\n") >= 0) {
				sb.Append('"').Append(v.Replace("\"", "\"\"")).Append('"');
			} else {
				sb.Append(v);
			}
		}
		sb.Append("\r\n");
	}

	private static string EscapeMarkdown(string v) => v.Replace("|", "\\|").Replace("\r\n", "<br>").Replace("\n", "<br>");

	private static string JsonString(string v) => System.Text.Json.JsonSerializer.Serialize(v);

	private static string SqlIdentifier(string name) => "[" + name.Replace("]", "]]") + "]";

	private static string SqlLiteral(string v) {
		if (v.Length == 0) {
			return "NULL";
		}
		if (CellValueParser.TryParseNumber(v, out _) && v.AsSpan().IndexOfAny(",%$¥€£ ") < 0) {
			return v;
		}
		return "'" + v.Replace("'", "''") + "'";
	}
}
