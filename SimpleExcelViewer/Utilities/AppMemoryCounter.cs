using RW.Common.WPF.Utilities.Timers;
using SimpleExcelViewer.Mvvm;
using System.Diagnostics;
using System.Windows.Threading;

namespace SimpleExcelViewer.Utilities;

internal class AppMemoryCounter : BindableBase, IDisposable {
	public string InfoText {
		get => GetValue<string>();
		private set => SetValue(value);
	}

	public string FullInfoText {
		get => GetValue<string>();
		private set => SetValue(value);
	}

	private readonly DispatcherTimerController dispatcherTimerController;

	public AppMemoryCounter() {
		dispatcherTimerController = new DispatcherTimerController(DispatcherPriority.Background, TimeSpan.FromSeconds(1), Tick);
		_ = System.Windows.Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => {
			dispatcherTimerController.Start();
		});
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
			$"{Localization.L.Get("Mem_WorkingSet")}: {FormatBytes(workingSet)}",
			$"{Localization.L.Get("Mem_Private")}: {FormatBytes(process.PrivateMemorySize64)}",
			$"{Localization.L.Get("Mem_Paged")}: {FormatBytes(process.PagedMemorySize64)}",
			$"{Localization.L.Get("Mem_Virtual")}: {FormatBytes(process.VirtualMemorySize64)}",
			$"{Localization.L.Get("Mem_GcHeap")}: {FormatBytes(GC.GetTotalMemory(false))}",
			$"{Localization.L.Get("Mem_Threads")}: {process.Threads.Count}",
			$"{Localization.L.Get("Mem_Handles")}: {process.HandleCount}",
			$"{Localization.L.Get("Mem_StartTime")}: {process.StartTime}",
		]);
		return (info, full);
	}

	private static string FormatBytes(long bytes) {
		return $"{bytes / 1024.0 / 1024.0:0.##} MB";
	}
}