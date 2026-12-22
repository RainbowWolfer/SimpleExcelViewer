using DevExpress.Mvvm;
using RW.Common.WPF.Utilities.Timers;
using System.Diagnostics;
using System.Windows.Threading;

namespace SimpleExcelViewer.Utilities;

internal class AppMemoryCounter : BindableBase, IDisposable {
	public string InfoText {
		get => GetProperty(() => InfoText);
		private set => SetProperty(() => InfoText, value);
	}

	public string FullInfoText {
		get => GetProperty(() => FullInfoText);
		private set => SetProperty(() => FullInfoText, value);
	}

	private readonly DispatcherTimerController dispatcherTimerController;

	public AppMemoryCounter() {
		dispatcherTimerController = new DispatcherTimerController(DispatcherPriority.Background, TimeSpan.FromSeconds(1), Tick);
		dispatcherTimerController.Start();
	}

	public void Dispose() {
		dispatcherTimerController.Dispose();
	}

	private async Task Tick() {
		(string info, string full) = await Task.Run(SampleCurrentProcessMemory);
		InfoText = info;
		FullInfoText = full;
	}

	private static (string Info, string Full) SampleCurrentProcessMemory() {
		using Process process = Process.GetCurrentProcess();
		long workingSet = process.WorkingSet64;
		string info = FormatBytes(workingSet);
		string full = string.Join(Environment.NewLine, [
			$"Working Set (Physical Memory): {FormatBytes(workingSet)}",
			$"Private Memory Size: {FormatBytes(process.PrivateMemorySize64)}",
			$"Paged Memory Size: {FormatBytes(process.PagedMemorySize64)}",
			$"Virtual Memory Size: {FormatBytes(process.VirtualMemorySize64)}",
			$"GC Heap Size: {FormatBytes(GC.GetTotalMemory(false))}",
			$"Thread Count: {process.Threads.Count}",
			$"Handle Count: {process.HandleCount}",
			$"Start Time: {process.StartTime}",
		]);
		return (info, full);
	}

	private static string FormatBytes(long bytes) {
		return $"{bytes / 1024.0 / 1024.0:0.##} MB";
	}
}