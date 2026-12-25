using SimpleExcelViewer.Interfaces;
using System.Collections.Concurrent;
using System.IO;

namespace SimpleExcelViewer.Models;

/// <summary>
/// 启动预读：命令行带文件时，在 WPF / 容器初始化之前就开始首屏解析，标签页创建后直接领取已就绪的工作簿，
/// 让文件 IO + 首屏解析与界面初始化完全重叠。
/// </summary>
public static class TableBookPrefetcher {
	private static readonly ConcurrentDictionary<string, Task<ITableBook>> Pending = new(StringComparer.OrdinalIgnoreCase);

	public static void Start(IEnumerable<string> paths, IReadOnlySet<string> validExtensions) {
		foreach (string raw in paths) {
			try {
				if (string.IsNullOrWhiteSpace(raw)) {
					continue;
				}
				string full = Path.GetFullPath(raw.Trim('"'));
				if (!validExtensions.Contains(Path.GetExtension(full)) || !File.Exists(full)) {
					continue;
				}
				Pending.TryAdd(full, TableBookLoader.OpenAsync(full));
			} catch {
				// 预读只是加速手段，任何异常都交给正常打开流程处理
			}
		}
	}

	public static bool TryTake(string fullPath, out Task<ITableBook> task) {
		return Pending.TryRemove(fullPath, out task!);
	}

	/// <summary>释放未被领取的预读结果（例如文件被拒绝打开或进程退出）。</summary>
	public static void DisposeUnclaimed() {
		foreach (string key in Pending.Keys) {
			if (Pending.TryRemove(key, out Task<ITableBook>? task)) {
				_ = task.ContinueWith(t => {
					if (t.Status == TaskStatus.RanToCompletion) {
						t.Result.Dispose();
					}
				}, TaskScheduler.Default);
			}
		}
	}
}
