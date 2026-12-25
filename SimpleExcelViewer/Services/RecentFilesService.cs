using DevExpress.Mvvm;
using Newtonsoft.Json;
using RW.Base.WPF.Interfaces;
using SimpleExcelViewer.Configs;
using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Data;

namespace SimpleExcelViewer.Services;

public interface IRecentFilesService {
	ICollectionView CollectionView { get; }
	bool IsEmpty { get; }
	void Update(string filePath);
	void Remove(string filePath);
	void ClearAllRecords();
}

/// <summary>
/// 最近文件：窗口显示后才在后台线程加载（不占用首屏启动时间）；写盘异步串行化，
/// 跨进程用命名 Mutex 保护且绝不跨 await 持有（Mutex 有线程亲和性）；忽略自身写入触发的文件监视事件。
/// </summary>
internal class RecentFilesService : BindableBase, IRecentFilesService, IAppClosedHandler, RW.Base.WPF.DependencyInjections.ISingletonDependency {
	private const int MaxRecords = 20;

	public string FilePath => appFolderConfig.RecentFilesConfigFilePath;

	private readonly AppFolderConfig appFolderConfig;
	private readonly FileSystemWatcher? watcher;
	private readonly object listLock = new();
	private readonly SemaphoreSlim ioGate = new(1, 1);
	private long lastSelfWriteTicks;
	private Timer? watcherDebounce;

	private static readonly Mutex FileMutex = new(false, @$"Global\{AppConfig.AppName}_{(Assembly.GetEntryAssembly()?.FullName ?? "default").GetHashCode():X}_RecentFilesMutex");

	public ObservableCollection<RecentFileItemModel> List { get; } = [];
	public ICollectionView CollectionView { get; }

	public bool IsEmpty => List.Count == 0;

	int IAppClosedHandler.Priority => 0;
	string IAppClosedHandler.Description => "Closing Recent Files Config";

	public RecentFilesService(AppFolderConfig appFolderConfig) {
		this.appFolderConfig = appFolderConfig;

		BindingOperations.EnableCollectionSynchronization(List, listLock, CollectionAccessCallback);
		List.CollectionChanged += List_CollectionChanged;

		CollectionView = CollectionViewSource.GetDefaultView(List);
		CollectionView.SortDescriptions.Add(new SortDescription(nameof(RecentFileItemModel.DateTime), ListSortDirection.Descending));

		try {
			watcher = new FileSystemWatcher {
				Path = Path.GetDirectoryName(FilePath)!,
				Filter = Path.GetFileName(FilePath)!,
				NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
			};
			watcher.Changed += Watcher_Changed;
			watcher.Renamed += Watcher_Changed;
			watcher.Created += Watcher_Changed;
			watcher.EnableRaisingEvents = true;
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		}

		// 不阻塞启动：后台加载，集合已启用跨线程同步
		_ = Task.Run(LoadFromFileSafe);
	}

	void IAppClosedHandler.AppClosed(AppCloseParameter parameter) {
		try {
			SaveToFileSafe();
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		} finally {
			watcher?.Dispose();
			watcherDebounce?.Dispose();
		}
	}

	private void List_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) {
		RaisePropertyChanged(() => IsEmpty);
	}

	private void CollectionAccessCallback(IEnumerable collection, object context, Action accessMethod, bool writeAccess) {
		lock (listLock) {
			accessMethod();
		}
	}

	private void Watcher_Changed(object sender, FileSystemEventArgs e) {
		// 自身写入后 1 秒内的事件忽略，避免每次保存都重读一遍
		if (Environment.TickCount64 - Interlocked.Read(ref lastSelfWriteTicks) < 1000) {
			return;
		}
		watcherDebounce?.Dispose();
		watcherDebounce = new Timer(_ => LoadFromFileSafe(), null, 200, Timeout.Infinite);
	}

	private void LoadFromFileSafe() {
		ioGate.Wait();
		bool mutexTaken = false;
		try {
			try {
				mutexTaken = FileMutex.WaitOne(2000);
			} catch (AbandonedMutexException) {
				mutexTaken = true;
			}

			for (int attempt = 0; attempt < 5; attempt++) {
				try {
					if (!File.Exists(FilePath)) {
						return;
					}
					string json = File.ReadAllText(FilePath);
					IReadOnlyList<RecentFileItemModel>? items = JsonConvert.DeserializeObject<IReadOnlyList<RecentFileItemModel>>(json);
					lock (listLock) {
						List.Clear();
						foreach (RecentFileItemModel item in items ?? []) {
							List.Add(item);
						}
					}
					return;
				} catch (IOException) {
					Thread.Sleep(100);
				} catch (JsonException je) {
					Debug.WriteLine(je);
					Thread.Sleep(100);
				}
			}
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		} finally {
			if (mutexTaken) {
				FileMutex.ReleaseMutex();
			}
			ioGate.Release();
		}
	}

	private void SaveToFileSafe() {
		ioGate.Wait();
		bool mutexTaken = false;
		try {
			try {
				mutexTaken = FileMutex.WaitOne(2000);
			} catch (AbandonedMutexException) {
				mutexTaken = true;
			}
			List<RecentFileItemModel> snapshot;
			lock (listLock) {
				snapshot = [.. List];
			}
			string json = JsonConvert.SerializeObject(snapshot, Formatting.Indented);
			string tempPath = FilePath + ".tmp";
			Interlocked.Exchange(ref lastSelfWriteTicks, Environment.TickCount64);
			File.WriteAllText(tempPath, json);
			File.Move(tempPath, FilePath, overwrite: true);
			Interlocked.Exchange(ref lastSelfWriteTicks, Environment.TickCount64);
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		} finally {
			if (mutexTaken) {
				FileMutex.ReleaseMutex();
			}
			ioGate.Release();
		}
	}

	private void SaveInBackground() => _ = Task.Run(SaveToFileSafe);

	public void Update(string filePath) {
		lock (listLock) {
			RecentFileItemModel? existing = List.FirstOrDefault(x => string.Equals(x.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
			if (existing != null) {
				int index = List.IndexOf(existing);
				List[index] = existing with { DateTime = DateTime.Now };
			} else {
				List.Add(new RecentFileItemModel(filePath, DateTime.Now));
			}

			while (List.Count > MaxRecords) {
				RecentFileItemModel? oldest = List.MinBy(x => x.DateTime);
				if (oldest is null) {
					break;
				}
				List.Remove(oldest);
			}
		}
		SaveInBackground();
	}

	public void Remove(string filePath) {
		lock (listLock) {
			RecentFileItemModel? existing = List.FirstOrDefault(x => string.Equals(x.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
			if (existing is null) {
				return;
			}
			List.Remove(existing);
		}
		SaveInBackground();
	}

	public void ClearAllRecords() {
		lock (listLock) {
			List.Clear();
		}
		SaveInBackground();
	}
}

public record class RecentFileItemModel(string FilePath, DateTime DateTime) {
	[JsonIgnore]
	public string FileName => Path.GetFileName(FilePath);

	[JsonIgnore]
	public string DirectoryName => Path.GetDirectoryName(FilePath) ?? string.Empty;

	[JsonIgnore]
	public bool Exists => File.Exists(FilePath);
}
