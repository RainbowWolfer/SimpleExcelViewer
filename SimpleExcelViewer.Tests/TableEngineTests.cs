using ClosedXML.Excel;
using RW.Common.Models;
using SimpleExcelViewer.Enums;
using SimpleExcelViewer.Interfaces;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.Models;
using SimpleExcelViewer.Mvvm;
using SimpleExcelViewer.Services;
using SimpleExcelViewer.ViewModels;
using SimpleExcelViewer.Views.Dialogs;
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
					VisibleColumns = [2, 0, 3],
					ColumnAlignments = new Dictionary<int, ColumnTextAlignment> { [0] = ColumnTextAlignment.Center, [2] = ColumnTextAlignment.Left },
				},
			],
		};
		byte[] sessionBytes = JsonSerializer.SerializeToUtf8Bytes(session, AppJsonContext.Default.SessionModel);
		SessionModel? parsedSession = JsonSerializer.Deserialize(sessionBytes, AppJsonContext.Default.SessionModel);
		Assert.NotNull(parsedSession);
		Assert.Equal(1, parsedSession!.SelectedIndex);
		Assert.Equal(280, parsedSession.Tabs[0].ColumnWidths![3]);
		Assert.Equal([2, 0, 3], parsedSession.Tabs[0].VisibleColumns);
		Assert.Equal(ColumnTextAlignment.Center, parsedSession.Tabs[0].ColumnAlignments![0]);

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

		internal void SetSilentCounter(int value) {
			_ = SetValue(value, nameof(Counter));
		}
	}

	[Fact]
	public async Task MemoryMappedDelimitedEngine_HandlesMultiWindowRfc4180SearchSortTailAppendAndImmediateRelease() {
		int oldPreview = TableBookLoader.FirstScreenPreviewBytes;
		long oldMmfThreshold = TableBookLoader.MemoryMapThresholdBytes;
		int oldMappedWindow = TableBookLoader.MappedWindowTargetBytes;
		int oldChunk = TableBookLoader.ChunkTargetBytes;
		int oldParallel = TableBookLoader.ParallelThresholdBytes;

		TableBookLoader.FirstScreenPreviewBytes = 4 * 1024;
		TableBookLoader.MemoryMapThresholdBytes = 8 * 1024;
		TableBookLoader.MappedWindowTargetBytes = 32 * 1024;
		TableBookLoader.ChunkTargetBytes = 32 * 1024;
		TableBookLoader.ParallelThresholdBytes = 8 * 1024;
		try {
			const int rowCount = 35000;
			StringBuilder sb = new(rowCount * 64);
			sb.Append("id,region,comment,amount\r\n");
			for (int i = 0; i < rowCount - 1; i++) {
				if (i % 7 == 0) {
					sb.Append(i).Append(",华东-").Append(i % 8).Append(",\"跨行备注\n第").Append(i).Append("单 \"\"加急\"\"\",")
						.Append((i * 1.25).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append("\r\n");
				} else {
					sb.Append(i).Append(",APAC-").Append(i % 16).Append(",normal shipment record,")
						.Append((i * 0.5).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append("\r\n");
				}
			}
			// 最后一行故意不带换行符，测试内存映射文件尾随未完成行的续接修正
			sb.Append(rowCount - 1).Append(",TAIL-0,partial_tail");

			string path = WriteFile("mmf_full.csv", sb.ToString(), new UTF8Encoding(false));
			using (ITableBook book = await LoadFullyAsync(path)) {
				FastDelimitedTableData sheet = Assert.IsType<FastDelimitedTableData>(Assert.Single(book.Sheets));
				Assert.True(sheet.IsMemoryMapped);
				Assert.Equal(rowCount, sheet.RowCount);
				Assert.Equal("跨行备注\n第0单 \"加急\"", sheet.GetCellText(0, 2));
				Assert.Equal("跨行备注\n第24500单 \"加急\"", sheet.GetCellText(24500, 2));
				Assert.Equal("partial_tail", sheet.GetCellText(rowCount - 1, 2));
				Assert.Equal(string.Empty, sheet.GetCellText(rowCount - 1, 3));

				// 整行字节预筛（精确字节 + ASCII 忽略大小写）+ 零分配数值解析排序
				SearchHit? cjkHit = TableSearch.FindNext(sheet, "第34993单", true, [0, 1, 2, 3], null, 0, -1, true, false, CancellationToken.None);
				Assert.Equal(new SearchHit(34993, 2), cjkHit);

				SearchHit? asciiHit = TableSearch.FindNext(sheet, "partial_TAIL", false, [0, 1, 2, 3], null, 0, -1, true, false, CancellationToken.None);
				Assert.Equal(new SearchHit(rowCount - 1, 2), asciiHit);

				Assert.True(sheet.TryGetCellNumber(200, 3, out double numVal));
				Assert.Equal(100.0, numVal, 3);

				int[] sortedDesc = TableSearch.Sort(sheet, 3, ascending: false, null, CancellationToken.None);
				Assert.Equal(34993, sortedDesc[0]); // 34993 * 1.25 = 43741.25 为最大数值，未填金额的末行排在最后
				Assert.Equal(rowCount - 1, sortedDesc[^1]);

				// 在映射保持打开期间向文件末尾追加完成上一行并新增一行
				File.AppendAllText(path, "_completed,88888.50\r\n35000,DELTA-1,appended_while_mapped,99999.75\r\n", new UTF8Encoding(false));
				TailAppendResult tailRes = await book.TryAppendNewDataAsync(CancellationToken.None);
				Assert.Equal(TailAppendResult.Appended, tailRes);
				Assert.Equal(rowCount + 1, sheet.RowCount);
				Assert.Equal("partial_tail_completed", sheet.GetCellText(rowCount - 1, 2));
				Assert.Equal("88888.50", sheet.GetCellText(rowCount - 1, 3));
				Assert.Equal("appended_while_mapped", sheet.GetCellText(rowCount, 2));
				Assert.True(sheet.TryGetCellNumber(rowCount, 3, out double deltaNum));
				Assert.Equal(99999.75, deltaNum, 3);
			}

			// Dispose 返回后内核映射句柄必须已同步彻底释放，允许立即截断与删除
			using (FileStream truncateCheck = new(path, FileMode.Truncate, FileAccess.Write, FileShare.None)) {
				Assert.Equal(0, truncateCheck.Length);
			}
			File.Delete(path);
			Assert.False(File.Exists(path));
		} finally {
			TableBookLoader.FirstScreenPreviewBytes = oldPreview;
			TableBookLoader.MemoryMapThresholdBytes = oldMmfThreshold;
			TableBookLoader.MappedWindowTargetBytes = oldMappedWindow;
			TableBookLoader.ChunkTargetBytes = oldChunk;
			TableBookLoader.ParallelThresholdBytes = oldParallel;
		}
	}

	[Fact]
	public async Task MemoryMappedDisposeMidIndexingAndConcurrentReads_NeverFaultsOrLeaksHandle() {
		int oldPreview = TableBookLoader.FirstScreenPreviewBytes;
		long oldMmfThreshold = TableBookLoader.MemoryMapThresholdBytes;
		int oldMappedWindow = TableBookLoader.MappedWindowTargetBytes;
		int oldParallel = TableBookLoader.ParallelThresholdBytes;

		TableBookLoader.FirstScreenPreviewBytes = 4 * 1024;
		TableBookLoader.MemoryMapThresholdBytes = 4 * 1024;
		TableBookLoader.MappedWindowTargetBytes = 64 * 1024;
		TableBookLoader.ParallelThresholdBytes = 8 * 1024;
		try {
			const int rowCount = 90000;
			StringBuilder sb = new(rowCount * 56);
			sb.Append("id,tag,payload,score\r\n");
			for (int i = 0; i < rowCount; i++) {
				sb.Append(i).Append(",TAG_").Append(i % 32).Append(",\"payload text #").Append(i).Append("\",").Append(i * 3).Append("\r\n");
			}
			string path = WriteFile("mmf_race.csv", sb.ToString(), new UTF8Encoding(false));

			for (int round = 0; round < 12; round++) {
				ITableBook book = await TableBookLoader.OpenAsync(path);
				ITableData sheet = book.Sheets[0];
				using CancellationTokenSource readerCts = new();
				CancellationToken readerToken = readerCts.Token;

				Task readerTask = Task.Run(() => {
					int iter = 0;
					while (!readerToken.IsCancellationRequested) {
						int currentRows = sheet.RowCount;
						if (currentRows > 0) {
							int r = (iter * 997) % currentRows;
							_ = sheet.GetCellText(r, 2);
							_ = sheet.TryGetCellNumber(r, 3, out _);
							Func<int, bool>? pre = sheet.CreateRowPrefilter("TAG_7", false);
							_ = pre?.Invoke(r);
						}
						iter++;
					}
				});

				await Task.Delay(round % 5);
				book.Dispose();
				readerCts.Cancel();
				await readerTask;
			}

			using (FileStream truncateCheck = new(path, FileMode.Truncate, FileAccess.Write, FileShare.None)) {
				Assert.Equal(0, truncateCheck.Length);
			}
			File.Delete(path);
			Assert.False(File.Exists(path));
		} finally {
			TableBookLoader.FirstScreenPreviewBytes = oldPreview;
			TableBookLoader.MemoryMapThresholdBytes = oldMmfThreshold;
			TableBookLoader.MappedWindowTargetBytes = oldMappedWindow;
			TableBookLoader.ParallelThresholdBytes = oldParallel;
		}
	}

	[Fact]
	public async Task JsonLinesMemoryMappedLoader_PoolsShortAsciiDiscoversLateColumnsAndReleasesFileAfterLoad() {
		int oldPreview = TableBookLoader.FirstScreenPreviewBytes;
		long oldMmfThreshold = TableBookLoader.MemoryMapThresholdBytes;
		TableBookLoader.FirstScreenPreviewBytes = 4 * 1024;
		TableBookLoader.MemoryMapThresholdBytes = 8 * 1024;
		try {
			const int rowCount = 15000;
			StringBuilder sb = new(rowCount * 96);
			for (int i = 0; i < rowCount; i++) {
				if (i == 12345) {
					sb.Append("{\"id\":").Append(i).Append(",\"level\":\"INFO\",\"msg\":\"中文日志_").Append(i)
						.Append("\",\"late_col\":\"LATE_VAL\"}\n");
				} else {
					sb.Append("{\"id\":").Append(i).Append(",\"level\":\"INFO\",\"msg\":\"escaped \\\"quote\\\" #").Append(i).Append("\"}\n");
				}
			}
			string path = WriteFile("mmf_events.jsonl", sb.ToString(), new UTF8Encoding(false));

			using ITableBook book = await LoadFullyAsync(path);
			ITableData sheet = Assert.Single(book.Sheets);
			Assert.Equal(rowCount, sheet.RowCount);
			Assert.Equal(4, sheet.ColumnCount);
			Assert.Equal("late_col", sheet.GetColumnName(3));
			Assert.Equal("LATE_VAL", sheet.GetCellText(12345, 3));
			Assert.Equal("中文日志_12345", sheet.GetCellText(12345, 2));
			Assert.Equal("escaped \"quote\" #10", sheet.GetCellText(10, 2));

			// 短 ASCII 字符串（如高频日志级别 "INFO"）命中去重池，共享同一引用以大幅压缩托管堆
			Assert.Same(sheet.GetCellText(0, 1), sheet.GetCellText(9000, 1));

			// JSONL 后台加载完成后即刻解除内存映射，即使标签页尚未关闭也不阻塞原文件截断改写
			using FileStream overwriteCheck = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
			Assert.True(overwriteCheck.Length > 0);
		} finally {
			TableBookLoader.FirstScreenPreviewBytes = oldPreview;
			TableBookLoader.MemoryMapThresholdBytes = oldMmfThreshold;
		}
	}

	[Fact]
	public void EmbeddedIconSubset_LoadsAllReferencedIconsWithOpticalGridAndGradientSupport() {
		Assert.True(RW.Icons.IconLibrary.IconCount >= 46);
		Assert.Equal(16, RW.Icons.IconLibrary.ResolveNativeSize(RW.Icons.IconNameEnum.Search_Regular, 16));
		Assert.Equal(24, RW.Icons.IconLibrary.ResolveNativeSize(RW.Icons.IconNameEnum.Search_Regular, 24));
		Assert.False(RW.Icons.IconLibrary.GetGeometry(RW.Icons.IconNameEnum.FolderOpen_Regular).IsEmpty());

		Assert.True(RW.Icons.IconLibrary.IsColored(RW.Icons.IconNameEnum.ErrorCircle_Color));
		IReadOnlyList<RW.Icons.ColoredPathLayer> layers = RW.Icons.IconLibrary.GetColoredLayers(RW.Icons.IconNameEnum.ErrorCircle_Color);
		Assert.NotEmpty(layers);
	}

	[Fact]
	public async Task ManageColumnsMultiSelectBatchAndAlignmentOverrides_WorkEndToEnd() {
		string csv = "time,motor_name,torque_1,torque_2\r\n0.01,MotorA,12.5,14.0\r\n0.02,MotorB,13.1,15.2\r\n";
		string path = WriteFile("signals.csv", csv, new UTF8Encoding(false));
		using ITableBook book = await LoadFullyAsync(path);
		TableModel model = new(book.Sheets[0]);

		// 默认推断：数值列右对齐，文本列左对齐
		Assert.Equal(ColumnTextAlignment.Right, model.GetEffectiveColumnAlignment(0));
		Assert.Equal(ColumnTextAlignment.Left, model.GetEffectiveColumnAlignment(1));
		Assert.Equal(ColumnTextAlignment.Right, model.GetEffectiveColumnAlignment(2));

		ManageColumnsDialogParameter param = new(model);
		ManageColumnsDialogViewModel vm = new();
		vm.InitializeDialogCommands();
		vm.InitializeContext(new object(), param);

		Assert.Equal(4, vm.DisplayedColumns.Count);

		// 1. 多选两行并通过行内属性联动批量将对齐改为 Center
		vm.DisplayedColumns[2].IsSelected = true;
		vm.DisplayedColumns[3].IsSelected = true;
		vm.DisplayedColumns[2].Alignment = ColumnTextAlignment.Center;
		Assert.Equal(ColumnTextAlignment.Center, vm.DisplayedColumns[3].Alignment);

		// 2. 搜索筛选 "torque" 后执行「移至顶部」与「仅显示所选列」
		vm.SearchText = "torque";
		Assert.Equal(2, vm.DisplayedColumns.Count);
		Assert.False(vm.CanDragReorder);
		vm.DisplayedColumns[0].IsSelected = true;
		vm.DisplayedColumns[1].IsSelected = true;
		vm.MoveTopCommand.Execute(null);
		vm.BatchShowOnlyCommand.Execute(null);
		vm.ClearSearchCommand.Execute(null);

		Assert.Equal(4, vm.DisplayedColumns.Count);
		Assert.Equal([2, 3, 0, 1], vm.DisplayedColumns.Select(c => c.DataIndex).ToArray());
		Assert.Equal([true, true, false, false], vm.DisplayedColumns.Select(c => c.IsChecked).ToArray());

		// 3. 全部取消勾选时校验拦截
		vm.ToggleAllDisplayedVisibility(); // 部分勾选 -> 全选
		Assert.Equal(true, vm.HeaderCheckState);
		vm.ToggleAllDisplayedVisibility(); // 全选 -> 全不选
		Assert.Equal(false, vm.HeaderCheckState);
		DialogCommand confirmCmd = vm.DialogCommands[0];
		DialogCommandResult blocked = vm.HandleDialogCommand(confirmCmd)!;
		Assert.False(blocked.CloseWindow);

		// 4. 恢复勾选前两列并确认提交到 TableModel
		vm.DisplayedColumns[0].IsChecked = true;
		vm.DisplayedColumns[1].IsChecked = true;
		DialogCommandResult accepted = vm.HandleDialogCommand(confirmCmd)!;
		Assert.True(accepted.CloseWindow);
		Assert.Equal(true, accepted.DialogResultFlag);

		model.ApplyColumnConfiguration(param.VisibleColumns, param.AlignmentOverrides);
		Assert.Equal([2, 3], model.CurrentColumnMap.ToArray());
		Assert.Equal(ColumnTextAlignment.Center, model.GetEffectiveColumnAlignment(2));
		Assert.Equal(ColumnTextAlignment.Center, model.GetEffectiveColumnAlignment(3));
		Assert.Equal([2, 3], model.CaptureVisibleColumnsForSession());
		Assert.Equal(ColumnTextAlignment.Center, model.CaptureColumnAlignmentsForSession()![2]);

		// 5. ResetColumns 恢复全部默认列与自动对齐推断
		model.ResetColumns();
		Assert.Null(model.CaptureVisibleColumnsForSession());
		Assert.Null(model.CaptureColumnAlignmentsForSession());
		Assert.Equal(ColumnTextAlignment.Right, model.GetEffectiveColumnAlignment(2));
	}

	[Fact]
	public void DialogKeyboardSemanticsAndReadOnlyConfirmationDefaults_AreConfiguredCorrectly() {
		AppSettingsModel defaults = new();
		Assert.False(defaults.ConfirmOnClosingApplication);
		Assert.False(defaults.ConfirmOnClosingSingleTab);
		Assert.False(defaults.ConfirmOnCancelLoading);
		Assert.True(defaults.ConfirmOnClosingOtherTabs);
		Assert.True(defaults.ConfirmOnClosingAllTabs);

		LibrariesDialogViewModel okVm = new();
		okVm.InitializeDialogCommands();
		Assert.Single(okVm.DialogCommands);
		Assert.True(okVm.DialogCommands[0].IsDefault);
		Assert.True(okVm.DialogCommands[0].IsCancel);

		AppSettingsDialogViewModel okCancelVm = new();
		okCancelVm.InitializeDialogCommands();
		Assert.Equal(2, okCancelVm.DialogCommands.Count);
		Assert.True(okCancelVm.DialogCommands[0].IsDefault);
		Assert.False(okCancelVm.DialogCommands[0].IsCancel);
		Assert.False(okCancelVm.DialogCommands[1].IsDefault);
		Assert.True(okCancelVm.DialogCommands[1].IsCancel);
	}
}
