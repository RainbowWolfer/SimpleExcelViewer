using SimpleExcelViewer.Interfaces;
using SimpleExcelViewer.Models;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace SimpleExcelViewer.Benchmarks;

/// <summary>
/// 可复现性能与内存基准：
/// - 默认模式：50 万行 CSV 首屏耗时、全量多核追平吞吐（MB/s）、全表搜索与数值排序耗时；
/// - --huge 模式：自动生成 > 2.35 GB 超大 CSV（突破 32 位 2 GB 偏移边界，含 RFC 4180 引号与中文 UTF-8）及 > 500 MB JSONL，
///   对比测试首屏秒开延迟、多核零拷贝 MemoryMappedFile 吞吐、托管 GC 堆内存占用与 > 2 GB 尾部精准寻址搜索。
/// 用法：
///   dotnet run -c Release --project SimpleExcelViewer.Benchmarks
///   dotnet run -c Release --project SimpleExcelViewer.Benchmarks -- --huge
/// </summary>
public static class Program {
	public static async Task Main(string[] args) {
		Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

		bool runHuge = args.Any(a => a.Equals("--huge", StringComparison.OrdinalIgnoreCase));
		await RunStandardCsvBenchmarkAsync(rows: 500_000);

		if (runHuge) {
			Console.WriteLine();
			await RunHugeMultiGigabyteCsvBenchmarkAsync(rows: 22_000_000);
			Console.WriteLine();
			await RunHugeJsonLinesBenchmarkAsync(rows: 3_200_000);
		}
	}

	private static async Task RunStandardCsvBenchmarkAsync(int rows) {
		string path = Path.Combine(Path.GetTempPath(), $"sev_bench_{Guid.NewGuid():N}.csv");
		try {
			await GenerateCsvAsync(path, rows, includeCjkAndQuotes: false);
			double mb = new FileInfo(path).Length / (1024.0 * 1024.0);
			Console.WriteLine($"[Standard CSV] Dataset: {rows:N0} rows, {mb:F1} MB");

			for (int round = 1; round <= 3; round++) {
				(double firstPaintMs, double totalMs, ITableBook book) = await MeasureLoadAsync(path);
				using (book) {
					FastDelimitedTableData sheet = (FastDelimitedTableData)book.Sheets[0];
					int[] cols = [.. Enumerable.Range(0, sheet.ColumnCount)];

					Stopwatch searchSw = Stopwatch.StartNew();
					SearchHit? hit = TableSearch.FindNext(sheet, "NEEDLE_LAST", false, cols, null, 0, -1, true, false, CancellationToken.None);
					searchSw.Stop();

					Stopwatch sortSw = Stopwatch.StartNew();
					int[] sorted = TableSearch.Sort(sheet, 3, ascending: false, null, CancellationToken.None);
					sortSw.Stop();

					Console.WriteLine(
						$"  Round {round}: FirstPaint={firstPaintMs,5:F1} ms | " +
						$"Full={totalMs,6:F1} ms ({mb / (totalMs / 1000.0),6:F0} MB/s, {sheet.RowCount:N0} rows, MMF={sheet.IsMemoryMapped}) | " +
						$"Search={searchSw.Elapsed.TotalMilliseconds,5:F1} ms (row={hit?.ViewRow}) | " +
						$"Sort={sortSw.Elapsed.TotalMilliseconds,6:F1} ms (top={sorted[0]})"
					);
				}
			}
		} finally {
			TryDeleteFile(path);
		}
	}

	private static async Task RunHugeMultiGigabyteCsvBenchmarkAsync(int rows) {
		string path = Path.Combine(Path.GetTempPath(), $"sev_huge_2gb_{Guid.NewGuid():N}.csv");
		try {
			Console.WriteLine($"[Huge >2GB CSV] Generating {rows:N0} rows synthetic dataset...");
			Stopwatch genSw = Stopwatch.StartNew();
			await GenerateCsvAsync(path, rows, includeCjkAndQuotes: true);
			genSw.Stop();

			long fileBytes = new FileInfo(path).Length;
			double fileMb = fileBytes / (1024.0 * 1024.0);
			double fileGb = fileBytes / (1024.0 * 1024.0 * 1024.0);
			Console.WriteLine($"[Huge >2GB CSV] Generated {fileMb:N1} MB ({fileGb:F2} GiB, > int.MaxValue={fileBytes > int.MaxValue}) in {genSw.Elapsed.TotalSeconds:F1} s");

			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
			long heapBefore = GC.GetTotalMemory(true);

			(double firstPaintMs, double totalMs, ITableBook book) = await MeasureLoadAsync(path);
			using (book) {
				FastDelimitedTableData sheet = (FastDelimitedTableData)book.Sheets[0];
				GC.Collect();
				GC.WaitForPendingFinalizers();
				GC.Collect();
				long heapAfter = GC.GetTotalMemory(true);
				using Process proc = Process.GetCurrentProcess();
				double managedDeltaMb = (heapAfter - heapBefore) / (1024.0 * 1024.0);
				double workingSetMb = proc.WorkingSet64 / (1024.0 * 1024.0);
				double privateBytesMb = proc.PrivateMemorySize64 / (1024.0 * 1024.0);

				int lastRow = sheet.RowCount - 1;
				string tailNote = sheet.GetCellText(rows - 2, 5);
				string finalId = sheet.GetCellText(lastRow, 0);

				int[] cols = [.. Enumerable.Range(0, sheet.ColumnCount)];
				Stopwatch searchSw = Stopwatch.StartNew();
				SearchHit? hit = TableSearch.FindNext(sheet, "NEEDLE_LAST", true, cols, null, 0, -1, true, false, CancellationToken.None);
				searchSw.Stop();

				Stopwatch filterSw = Stopwatch.StartNew();
				int[] filtered = TableSearch.Filter(sheet, "NEEDLE_LAST", RowFilterMode.Contains, true, cols, null, CancellationToken.None);
				filterSw.Stop();

				Console.WriteLine(
					$"  Result : FirstPaint={firstPaintMs:F2} ms | FullIndex={totalMs:F0} ms ({fileMb / (totalMs / 1000.0):N0} MB/s) | " +
					$"Rows={sheet.RowCount:N0} | MMF={sheet.IsMemoryMapped}"
				);
				Console.WriteLine(
					$"  Memory : File={fileMb:N1} MB -> ManagedHeapDelta={managedDeltaMb:N1} MB | PrivateCommit={privateBytesMb:N1} MB | WorkingSet={workingSetMb:N1} MB"
				);
				Console.WriteLine(
					$"  >2GiB  : TailRow({rows - 2:N0})='{tailNote}', FinalId={finalId} | " +
					$"Search(22M rows)={searchSw.Elapsed.TotalMilliseconds:F1} ms (hit={hit?.ViewRow:N0}) | " +
					$"Filter(22M rows)={filterSw.Elapsed.TotalMilliseconds:F1} ms (matches={filtered.Length})"
				);

				if (sheet.RowCount != rows || hit?.ViewRow != rows - 2 || finalId != (rows - 1).ToString(CultureInfo.InvariantCulture)) {
					throw new InvalidOperationException($"Verification failed past 2 GiB boundary! RowCount={sheet.RowCount}, Hit={hit?.ViewRow}, FinalId={finalId}");
				}
			}
		} finally {
			TryDeleteFile(path);
		}
	}

	private static async Task RunHugeJsonLinesBenchmarkAsync(int rows) {
		string path = Path.Combine(Path.GetTempPath(), $"sev_huge_jsonl_{Guid.NewGuid():N}.jsonl");
		try {
			Console.WriteLine($"[Huge JSONL] Generating {rows:N0} lines synthetic dataset...");
			Stopwatch genSw = Stopwatch.StartNew();
			await GenerateJsonLinesAsync(path, rows);
			genSw.Stop();

			long fileBytes = new FileInfo(path).Length;
			double fileMb = fileBytes / (1024.0 * 1024.0);
			Console.WriteLine($"[Huge JSONL] Generated {fileMb:N1} MB in {genSw.Elapsed.TotalSeconds:F1} s");

			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
			long heapBefore = GC.GetTotalMemory(true);

			(double firstPaintMs, double totalMs, ITableBook book) = await MeasureLoadAsync(path);
			using (book) {
				ITableData sheet = book.Sheets[0];
				GC.Collect();
				GC.WaitForPendingFinalizers();
				GC.Collect();
				long heapAfter = GC.GetTotalMemory(true);
				double managedDeltaMb = (heapAfter - heapBefore) / (1024.0 * 1024.0);

				string lastMsg = sheet.GetCellText(rows - 1, 4);
				Console.WriteLine(
					$"  Result : FirstPaint={firstPaintMs:F2} ms | FullIndex={totalMs:F0} ms ({fileMb / (totalMs / 1000.0):N0} MB/s) | " +
					$"Rows={sheet.RowCount:N0}, Cols={sheet.ColumnCount} | ManagedHeapDelta={managedDeltaMb:N1} MB | TailMsg='{lastMsg}'"
				);

				if (sheet.RowCount != rows || lastMsg != "FINAL_JSONL_EVENT") {
					throw new InvalidOperationException($"JSONL verification failed! RowCount={sheet.RowCount}, TailMsg={lastMsg}");
				}
			}
		} finally {
			TryDeleteFile(path);
		}
	}

	private static async Task<(double FirstPaintMs, double TotalMs, ITableBook Book)> MeasureLoadAsync(string path) {
		Stopwatch firstPaint = Stopwatch.StartNew();
		TaskCompletionSource fullDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
		ITableBook book = await TableBookLoader.OpenAsync(path);
		firstPaint.Stop();

		Stopwatch full = Stopwatch.StartNew();
		if (book.IsBackgroundLoading) {
			book.StatusChanged += () => {
				if (!book.IsBackgroundLoading) {
					fullDone.TrySetResult();
				}
			};
			if (book.IsBackgroundLoading) {
				await fullDone.Task;
			}
		}
		full.Stop();
		return (firstPaint.Elapsed.TotalMilliseconds, firstPaint.Elapsed.TotalMilliseconds + full.Elapsed.TotalMilliseconds, book);
	}

	private static async Task GenerateCsvAsync(string path, int rows, bool includeCjkAndQuotes) {
		await using FileStream fs = new(path, FileMode.Create, FileAccess.Write, FileShare.None, 4 * 1024 * 1024);
		await using StreamWriter writer = new(fs, new UTF8Encoding(false), 4 * 1024 * 1024);
		await writer.WriteAsync("id,category,region,amount,timestamp,note\r\n");

		StringBuilder batch = new(1 << 20);
		for (int i = 0; i < rows; i++) {
			string note;
			if (i == rows - 2) {
				note = "NEEDLE_LAST";
			} else if (includeCjkAndQuotes && (i & 15) == 0) {
				note = "\"华东干线批次 #\"\"FAST\"\" 正常签收，零丢包验证记录\"";
			} else {
				note = "standard shipment record with moderate text payload for throughput testing";
			}

			batch.Append(i)
				.Append(",CAT_").Append(i & 63)
				.Append(",APAC-").Append(i & 15)
				.Append(',').Append(((i * 17 % 100000) * 0.25).ToString("F2", CultureInfo.InvariantCulture))
				.Append(",2026-12-25 18:30:00,")
				.Append(note)
				.Append("\r\n");

			if (batch.Length >= (1 << 19)) {
				await writer.WriteAsync(batch);
				batch.Clear();
			}
		}
		if (batch.Length > 0) {
			await writer.WriteAsync(batch);
		}
	}

	private static async Task GenerateJsonLinesAsync(string path, int rows) {
		await using FileStream fs = new(path, FileMode.Create, FileAccess.Write, FileShare.None, 4 * 1024 * 1024);
		await using StreamWriter writer = new(fs, new UTF8Encoding(false), 4 * 1024 * 1024);

		StringBuilder batch = new(1 << 20);
		string[] levels = ["INFO", "WARN", "ERROR", "DEBUG"];
		string[] services = ["gateway", "order-engine", "settlement", "inventory"];
		for (int i = 0; i < rows; i++) {
			string msg = i == rows - 1 ? "FINAL_JSONL_EVENT" : "request processed cleanly in region ap-east-1";
			batch.Append("{\"id\":").Append(i)
				.Append(",\"level\":\"").Append(levels[i & 3])
				.Append("\",\"service\":\"").Append(services[i & 3])
				.Append("\",\"status\":").Append((i & 7) == 0 ? 201 : 200)
				.Append(",\"message\":\"").Append(msg)
				.Append("\"}\n");

			if (batch.Length >= (1 << 19)) {
				await writer.WriteAsync(batch);
				batch.Clear();
			}
		}
		if (batch.Length > 0) {
			await writer.WriteAsync(batch);
		}
	}

	private static void TryDeleteFile(string path) {
		try {
			if (File.Exists(path)) {
				File.Delete(path);
			}
		} catch {
		}
	}
}
