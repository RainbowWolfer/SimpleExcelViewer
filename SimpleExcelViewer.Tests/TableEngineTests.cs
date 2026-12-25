using ClosedXML.Excel;
using RW.Common.Models;
using SimpleExcelViewer.Enums;
using SimpleExcelViewer.Interfaces;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.Models;
using SimpleExcelViewer.Mvvm;
using SimpleExcelViewer.Services;
using SimpleExcelViewer.ViewModels;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace SimpleExcelViewer.Tests;

/// <summary>
/// 表格解析、编码识别、多核搜索/排序/过滤、尾随追加、多语言与跳转解析的回归测试。
/// </summary>
public sealed class TableEngineTests : IDisposable {
	private readonly string _tempDir;

	static TableEngineTests() {
		Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
	}

	public TableEngineTests() {
		_tempDir = Path.Combine(Path.GetTempPath(), "SimpleExcelViewer_Tests_" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(_tempDir);
	}

	public void Dispose() {
		try {
			if (Directory.Exists(_tempDir)) {
				Directory.Delete(_tempDir, recursive: true);
			}
		} catch {
		}
	}

	private string WriteFile(string name, string content, Encoding encoding) {
		string path = Path.Combine(_tempDir, name);
		File.WriteAllBytes(path, [.. encoding.GetPreamble(), .. encoding.GetBytes(content)]);
		return path;
	}

	private static async Task<ITableBook> LoadFullyAsync(string path, TableOpenOptions? options = null) {
		ITableBook book = await TableBookLoader.OpenAsync(path, options);
		for (int i = 0; i < 400 && book.IsBackgroundLoading; i++) {
			await Task.Delay(15);
		}
		Assert.False(book.IsBackgroundLoading);
		return book;
	}

	[Fact]
	public async Task Utf16MultiCoreIndexing_PreservesEveryRowAcrossPartialWorkerPages() {
		// P0-1 回归：强制小预览 / 小并行阈值，使后台多核产生多个未满 16384 行的子页，逐行核对无错位
		int oldPreview = TableBookLoader.FirstScreenPreviewBytes;
		int oldParallel = TableBookLoader.ParallelThresholdBytes;
		int oldChunk = TableBookLoader.ChunkTargetBytes;
		TableBookLoader.FirstScreenPreviewBytes = 4 * 1024;
		TableBookLoader.ParallelThresholdBytes = 16 * 1024;
		TableBookLoader.ChunkTargetBytes = 128 * 1024;
		try {
			const int rowCount = 25000;
			StringBuilder sb = new();
			sb.Append("id,label,amount\r\n");
			for (int i = 0; i < rowCount; i++) {
				sb.Append(i).Append(",行_").Append(i).Append(',').Append(i * 10).Append("\r\n");
			}
			string path = WriteFile("utf16.csv", sb.ToString(), Encoding.Unicode);

			using ITableBook book = await LoadFullyAsync(path);
			ITableData sheet = Assert.Single(book.Sheets);
			Assert.Equal(rowCount, sheet.RowCount);
			for (int i = 0; i < rowCount; i += 97) {
				Assert.Equal(i.ToString(), sheet.GetCellText(i, 0));
				Assert.Equal($"行_{i}", sheet.GetCellText(i, 1));
				Assert.Equal((i * 10).ToString(), sheet.GetCellText(i, 2));
			}
			Assert.Equal((rowCount - 1).ToString(), sheet.GetCellText(rowCount - 1, 0));
		} finally {
			TableBookLoader.FirstScreenPreviewBytes = oldPreview;
			TableBookLoader.ParallelThresholdBytes = oldParallel;
			TableBookLoader.ChunkTargetBytes = oldChunk;
		}
	}

	[Fact]
	public async Task ChunkBoundaryAndUnquotedStrayQuotes_ParseIdenticallyToSequential() {
		// 含跨行双引号、转义 ""、以及未加引号字段里的孤立双引号（5" screen 破坏引号奇偶性）
		int oldPreview = TableBookLoader.FirstScreenPreviewBytes;
		int oldParallel = TableBookLoader.ParallelThresholdBytes;
		int oldChunk = TableBookLoader.ChunkTargetBytes;
		TableBookLoader.FirstScreenPreviewBytes = 512;
		TableBookLoader.ParallelThresholdBytes = 1024;
		TableBookLoader.ChunkTargetBytes = 4096;
		try {
			StringBuilder sb = new();
			sb.Append("idx,desc,note\n");
			for (int i = 0; i < 600; i++) {
				if (i % 3 == 0) {
					sb.Append(i).Append(",\"line1\nline2 \"\"q\"\" #").Append(i).Append("\",ok\r\n");
				} else if (i % 3 == 1) {
					sb.Append(i).Append(",5\" display panel,plain\n");
				} else {
					sb.Append(i).Append(",normal,").Append(i * 2).Append("\r\n");
				}
			}
			string path = WriteFile("rfc4180.csv", sb.ToString(), new UTF8Encoding(false));

			using ITableBook book = await LoadFullyAsync(path);
			ITableData sheet = Assert.Single(book.Sheets);
			Assert.Equal(600, sheet.RowCount);
			Assert.Equal("line1\nline2 \"q\" #0", sheet.GetCellText(0, 1));
			Assert.Equal("5\" display panel", sheet.GetCellText(1, 1));
			Assert.Equal("line1\nline2 \"q\" #597", sheet.GetCellText(597, 1));
			Assert.Equal("1198", sheet.GetCellText(599, 2));
		} finally {
			TableBookLoader.FirstScreenPreviewBytes = oldPreview;
			TableBookLoader.ParallelThresholdBytes = oldParallel;
			TableBookLoader.ChunkTargetBytes = oldChunk;
		}
	}

	[Fact]
	public async Task RowsWiderThanHeader_AndEmptyHeader_ArePreserved() {
		// P0-7 回归：空列头自动补为 Column N，超宽数据行的多出字段不丢失
		string csv = "a,,c\n1,2,3,extra4,extra5\n6,7,8\n";
		string path = WriteFile("ragged.csv", csv, new UTF8Encoding(false));

		using ITableBook book = await LoadFullyAsync(path);
		ITableData sheet = Assert.Single(book.Sheets);
		Assert.Equal(5, sheet.ColumnCount);
		Assert.Equal("Column 2", sheet.GetColumnName(1));
		Assert.Equal("Column 4", sheet.GetColumnName(3));
		Assert.Equal("extra4", sheet.GetCellText(0, 3));
		Assert.Equal("extra5", sheet.GetCellText(0, 4));
		Assert.Equal(string.Empty, sheet.GetCellText(1, 4));
	}

	[Fact]
	public void EncodingDetector_DistinguishesGb18030FromWindows1252AndUtf32Be() {
		// P0-6 回归：西欧单字节重音字符不再被误当成 GB18030 解出乱码
		string french = string.Concat(Enumerable.Repeat("nom;prénom;résumé;café;naïve\r\nJean;Émilie;très réussi;oui;à côté\r\n", 8));
		byte[] win1252 = Encoding.GetEncoding(1252).GetBytes(french);
		DelimitedFormatInfo detectedFrench = TextEncodingDetector.Detect(win1252, ".csv");
		Assert.Equal(1252, detectedFrench.Encoding.CodePage);
		Assert.Equal(';', detectedFrench.Delimiter);

		string chinese = string.Concat(Enumerable.Repeat("编号,姓名,城市,备注\r\n1,张三,上海,正常订单\r\n", 8));
		byte[] gbk = Encoding.GetEncoding(54936).GetBytes(chinese);
		DelimitedFormatInfo detectedChinese = TextEncodingDetector.Detect(gbk, ".csv");
		Assert.Equal(54936, detectedChinese.Encoding.CodePage);
		Assert.Equal(',', detectedChinese.Delimiter);

		byte[] utf32Be = [0x00, 0x00, 0xFE, 0xFF, .. new UTF32Encoding(true, false).GetBytes("a,b\n1,2\n")];
		DelimitedFormatInfo detectedUtf32 = TextEncodingDetector.Detect(utf32Be, ".csv");
		Assert.Equal(12001, detectedUtf32.Encoding.CodePage);
	}

	[Fact]
	public void RegexFactory_NeverHangsOnCatastrophicBacktracking() {
		// P0-4 回归：经典 (a+)+$ 面对长串 a 加 X 时必须在百毫秒内返回，绝不卡死渲染线程
		Regex? regex = RegexFactory.Create(@"^(a+)+$");
		Assert.NotNull(regex);
		string evil = new string('a', 4000) + "X";
		bool matched;
		try {
			matched = regex.IsMatch(evil);
		} catch (RegexMatchTimeoutException) {
			matched = false;
		}
		Assert.False(matched);
	}

	[Fact]
	public async Task SearchSortFilterAndTailAppend_WorkTogether() {
		string path = WriteFile("ops.csv", "name,score\nBob,20\nAlice,100\nCharlie,3.5\nAlice2,100\n", new UTF8Encoding(false));
		using ITableBook book = await LoadFullyAsync(path);
		ITableData sheet = Assert.Single(book.Sheets);

		// 数值列稳定排序（100 == 100 保持 Alice 在 Alice2 前）
		int[] desc = TableSearch.Sort(sheet, 1, ascending: false, baseRows: null, CancellationToken.None);
		Assert.Equal([1, 3, 0, 2], desc);

		// 过滤 + 排序组合
		int[] filtered = TableSearch.Filter(sheet, "alice", RowFilterMode.Contains, matchCase: false, [0, 1], null, CancellationToken.None);
		Assert.Equal([1, 3], filtered);

		// 环绕搜索 + 命中计数
		SearchHit? hit = TableSearch.FindNext(sheet, "bob", false, [0, 1], null, startViewRow: 2, startMapIndex: 0, forward: true, includeStart: false, CancellationToken.None);
		Assert.Equal(new SearchHit(0, 0), hit);
		SearchCountResult count = TableSearch.Count(sheet, "100", false, [0, 1], null, 3, 1, CancellationToken.None);
		Assert.Equal(new SearchCountResult(2, 2), count);

		// 尾随增量追加
		File.AppendAllText(path, "Delta,999\n", new UTF8Encoding(false));
		TailAppendResult append = await book.TryAppendNewDataAsync(CancellationToken.None);
		Assert.Equal(TailAppendResult.Appended, append);
		Assert.Equal(5, sheet.RowCount);
		Assert.Equal("Delta", sheet.GetCellText(4, 0));
		Assert.Equal("999", sheet.GetCellText(4, 1));
	}

	[Fact]
	public async Task ExcelLoader_FormatsNumbersTrimsTrailingBlankRowsAndLoadsMultipleSheets() {
		string path = Path.Combine(_tempDir, "sample.xlsx");
		using (XLWorkbook wb = new()) {
			IXLWorksheet s1 = wb.Worksheets.Add("Sales");
			s1.Cell(1, 1).Value = "Item";
			s1.Cell(1, 2).Value = "Rate";
			s1.Cell(2, 1).Value = "A";
			s1.Cell(2, 2).Value = 0.125;
			s1.Cell(2, 2).Style.NumberFormat.Format = "0.0%";
			// 第 5 行留空样式，不应出现在末尾
			s1.Cell(5, 1).Style.Font.Bold = true;

			IXLWorksheet s2 = wb.Worksheets.Add("Detail");
			s2.Cell(1, 1).Value = "Code";
			s2.Cell(2, 1).Value = "X01";
			wb.SaveAs(path);
		}

		using ITableBook book = await LoadFullyAsync(path);
		Assert.Equal(2, book.Sheets.Count);
		Assert.Equal(1, book.Sheets[0].RowCount);
		Assert.Equal("12.5%", book.Sheets[0].GetCellText(0, 1));
		Assert.Equal("X01", book.Sheets[1].GetCellText(0, 0));
	}

	[Fact]
	public async Task JsonLinesLoader_DiscoversColumnsAcrossRows() {
		string jsonl = "{\"id\":1,\"name\":\"alpha\"}\n{\"id\":2,\"extra\":true,\"nested\":{\"k\":9}}\n";
		string path = WriteFile("events.jsonl", jsonl, new UTF8Encoding(false));

		using ITableBook book = await LoadFullyAsync(path);
		ITableData sheet = Assert.Single(book.Sheets);
		Assert.Equal(2, sheet.RowCount);
		Assert.Equal(4, sheet.ColumnCount);
		Assert.Equal("alpha", sheet.GetCellText(0, 1));
		Assert.Equal("true", sheet.GetCellText(1, 2));
		Assert.Equal("{\"k\":9}", sheet.GetCellText(1, 3));
	}

	[Fact]
	public void LocalizationDictionaries_HaveIdenticalKeysAndHotSwitchWorks() {
		HashSet<string> en = [.. Strings.English.Keys];
		HashSet<string> zh = [.. Strings.ChineseSimplified.Keys];
		Assert.Empty(en.Except(zh));
		Assert.Empty(zh.Except(en));

		LocalizationManager.Instance.SetLanguage(Enums.AppLanguage.ChineseSimplified);
		Assert.Equal("文件", L.Get("Menu_File"));
		LocalizationManager.Instance.SetLanguage(Enums.AppLanguage.English);
		Assert.Equal("File", L.Get("Menu_File"));
	}

	[Theory]
	[InlineData("120", 119, null)]
	[InlineData("C15", 14, 2)]
	[InlineData("AA10", 9, 26)]
	[InlineData("12:4", 11, 3)]
	[InlineData("R8C2", 7, 1)]
	public void GoToParser_AcceptsCommonAddresses(string input, int expectedRow, int? expectedCol) {
		Assert.True(TabItemViewModel.TryParseGoTo(input, out int row, out int? col));
		Assert.Equal(expectedRow, row);
		Assert.Equal(expectedCol, col);
	}

	[Fact]
	public void AppJsonContext_SourceGeneratedRoundTrip_WorksForAllFourConfigs() {
		// 1. AppSettingsModel + Clone / CopyTo (System.Text.Json 源生成零反射往返)
		AppSettingsModel settings = new() {
			AllowMultipleInstances = true,
			AppLanguage = AppLanguage.ChineseSimplified,
			AppTheme = AppTheme.Dark,
			RestoreLastSession = false,
			ConfirmOnClosingSingleTab = false,
			WindowPlacement = new WindowPlacementModel { Left = 120, Top = 80, Width = 1440, Height = 900, IsMaximized = true },
		};
		AppSettingsModel cloned = settings.Clone();
		Assert.True(cloned.AllowMultipleInstances);
		Assert.Equal(AppTheme.Dark, cloned.AppTheme);
		Assert.NotSame(settings.WindowPlacement, cloned.WindowPlacement);

		byte[] settingsBytes = JsonSerializer.SerializeToUtf8Bytes(settings, AppJsonContext.Default.AppSettingsModel);
		AppSettingsModel? parsedSettings = JsonSerializer.Deserialize(settingsBytes, AppJsonContext.Default.AppSettingsModel);
		Assert.NotNull(parsedSettings);
		Assert.Equal(AppLanguage.ChineseSimplified, parsedSettings!.AppLanguage);
		Assert.Equal(1440, parsedSettings.WindowPlacement!.Width);

		AppSettingsModel copyTarget = new() { WindowPlacement = new WindowPlacementModel { Left = 10, Top = 20, Width = 800, Height = 600 } };
		cloned.ConfirmOnClosingAllTabs = false;
		cloned.CopyTo(copyTarget);
		Assert.False(copyTarget.ConfirmOnClosingAllTabs);
		Assert.Equal(800, copyTarget.WindowPlacement!.Width);

		// 2. SessionModel (含 Dictionary<int, int> ColumnWidths)
		SessionModel session = new() {
			SelectedIndex = 1,
			Tabs = [
				new TabSessionState {
					FilePath = @"C:\Data\orders.csv",
					SheetIndex = 2,
					IsTransposed = true,
					ColumnHeaderType = ColumnHeaderType.Name_Alphabet,
					FollowTail = true,
					FirstVisibleRow = 420,
					ColumnWidths = new Dictionary<int, int> { [0] = 160, [3] = 280 },
				},
			],
		};
		byte[] sessionBytes = JsonSerializer.SerializeToUtf8Bytes(session, AppJsonContext.Default.SessionModel);
		SessionModel? parsedSession = JsonSerializer.Deserialize(sessionBytes, AppJsonContext.Default.SessionModel);
		Assert.NotNull(parsedSession);
		Assert.Equal(1, parsedSession!.SelectedIndex);
		Assert.Equal(280, parsedSession.Tabs[0].ColumnWidths![3]);

		// 3. List<RecentFileItemModel>
		DateTime ts = new(2026, 12, 25, 23, 0, 0, DateTimeKind.Local);
		List<RecentFileItemModel> recents = [new RecentFileItemModel(@"C:\Logs\events.jsonl", ts)];
		byte[] recentBytes = JsonSerializer.SerializeToUtf8Bytes(recents, AppJsonContext.Default.ListRecentFileItemModel);
		List<RecentFileItemModel>? parsedRecents = JsonSerializer.Deserialize(recentBytes, AppJsonContext.Default.ListRecentFileItemModel);
		Assert.NotNull(parsedRecents);
		Assert.Equal("events.jsonl", Assert.Single(parsedRecents!).FileName);

		// 4. RegexConfigModel (含 RW.Common.Models.SimpleColor)
		RegexConfigModel regexCfg = new() {
			Items = [
				new RegexConfigModelItem {
					Regex = "ERROR|WARN",
					EnableBackColor = true,
					EnableTextColor = false,
					BackColor = new SimpleColor(255, 180, 40, 40),
					TextColor = new SimpleColor(255, 255, 255, 255),
				},
			],
		};
		byte[] regexBytes = JsonSerializer.SerializeToUtf8Bytes(regexCfg, AppJsonContext.Default.RegexConfigModel);
		RegexConfigModel? parsedRegex = JsonSerializer.Deserialize(regexBytes, AppJsonContext.Default.RegexConfigModel);
		Assert.NotNull(parsedRegex);
		Assert.Equal((byte)180, Assert.Single(parsedRegex!.Items).BackColor.R);
	}

	[Fact]
	public async Task MvvmPrimitives_BindableBaseAndCommands_WorkWithoutExpressionTrees() {
		SampleBindable vm = new();
		List<string?> raised = [];
		vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

		Assert.Equal(0, vm.Counter);
		vm.Counter = 5;
		vm.Counter = 5; // 重复值不触发通知
		Assert.Equal(["Counter"], raised);

		vm.SetSilentCounter(99);
		Assert.Equal(99, vm.Counter);
		Assert.Equal(1, vm.SideEffectCalls); // SetSilentCounter 仅更新值与通知，不再走 setter 副作用
		Assert.Equal(["Counter", "Counter"], raised);

		int clicks = 0;
		bool canClick = false;
		DelegateCommand cmd = new(() => clicks++, () => canClick);
		Assert.False(cmd.CanExecute(null));
		cmd.Execute(null);
		Assert.Equal(0, clicks);

		canClick = true;
		Assert.True(cmd.CanExecute(null));
		cmd.Execute(null);
		Assert.Equal(1, clicks);

		DelegateCommand<int> typedCmd = new(v => clicks += v, v => v > 0);
		Assert.False(typedCmd.CanExecute(null)); // 非空值类型传 null 安全返回 false
		Assert.False(typedCmd.CanExecute(-2));
		typedCmd.Execute(4);
		Assert.Equal(5, clicks);

		TaskCompletionSource gate = new();
		AsyncCommand asyncCmd = new(async () => {
			await gate.Task;
			clicks += 10;
		});
		Assert.True(asyncCmd.CanExecute(null));
		asyncCmd.Execute(null);
		Assert.False(asyncCmd.CanExecute(null)); // 执行期间防重入禁用
		gate.SetResult();
		await Task.Delay(30);
		Assert.True(asyncCmd.CanExecute(null));
		Assert.Equal(15, clicks);
	}

	private sealed class SampleBindable : BindableBase {
		public int SideEffectCalls { get; private set; }

		public int Counter {
			get => GetValue<int>();
			set {
				if (SetValue(value)) {
					SideEffectCalls++;
				}
			}
		}

		public void SetSilentCounter(int value) {
			_ = SetValue(value, nameof(Counter));
		}
	}
}
