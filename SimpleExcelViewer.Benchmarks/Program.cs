using SimpleExcelViewer.Interfaces;
using SimpleExcelViewer.Models;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace SimpleExcelViewer.Benchmarks;

/// <summary>
/// 轻量可复现基准：测量 50 万行 CSV 的首屏返回耗时（First-Paint）、全量多核追平吞吐（MB/s）、全表搜索与排序耗时。
/// 用法：dotnet run -c Release --project SimpleExcelViewer.Benchmarks
/// </summary>
public static class Program {
	public static async Task Main() {
		Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

		const int rows = 500_000;
		string path = Path.Combine(Path.GetTempPath(), $"sev_bench_{Guid.NewGuid():N}.csv");
		try {
			await GenerateCsvAsync(path, rows);
			double mb = new FileInfo(path).Length / (1024.0 * 1024.0);
			Console.WriteLine($"Dataset: {rows:N0} rows, {mb:F1} MB");

			for (int round = 1; round <= 3; round++) {
				Stopwatch firstPaint = Stopwatch.StartNew();
				TaskCompletionSource fullDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
				using ITableBook book = await TableBookLoader.OpenAsync(path);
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

				ITableData sheet = book.Sheets[0];
				int[] cols = [.. Enumerable.Range(0, sheet.ColumnCount)];

				Stopwatch searchSw = Stopwatch.StartNew();
				SearchHit? hit = TableSearch.FindNext(sheet, "NEEDLE_LAST", false, cols, null, 0, -1, true, false, CancellationToken.None);
				searchSw.Stop();

				Stopwatch sortSw = Stopwatch.StartNew();
				int[] sorted = TableSearch.Sort(sheet, 3, ascending: false, null, CancellationToken.None);
				sortSw.Stop();

				double totalMs = firstPaint.Elapsed.TotalMilliseconds + full.Elapsed.TotalMilliseconds;
				Console.WriteLine(
					$"Round {round}: FirstPaint={firstPaint.Elapsed.TotalMilliseconds,6:F1} ms | " +
					$"Full={totalMs,6:F1} ms ({mb / (totalMs / 1000.0),6:F0} MB/s, {sheet.RowCount:N0} rows) | " +
					$"Search(miss->last)={searchSw.Elapsed.TotalMilliseconds,5:F1} ms (row={hit?.ViewRow}) | " +
					$"Sort(500k num)={sortSw.Elapsed.TotalMilliseconds,6:F1} ms (top={sorted[0]})"
				);
			}
		} finally {
			if (File.Exists(path)) {
				File.Delete(path);
			}
		}
	}

	private static async Task GenerateCsvAsync(string path, int rows) {
		await using FileStream fs = new(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
		await using StreamWriter writer = new(fs, new UTF8Encoding(false), 1 << 20);
		await writer.WriteAsync("id,category,region,amount,timestamp,note\r\n");
		for (int i = 0; i < rows; i++) {
			string note = i == rows - 2 ? "NEEDLE_LAST" : "standard shipment record with moderate text payload";
			await writer.WriteAsync($"{i},CAT_{i % 64},APAC-{i % 16},{(i * 17 % 100000) * 0.25:F2},2026-12-24 15:00:00,{note}\r\n");
		}
	}
}
