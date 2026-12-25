using SimpleExcelViewer.Configs;
using SimpleExcelViewer.Mvvm;
using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Data;

namespace SimpleExcelViewer.Services;

public interface IRecentFilesService {
	ICollectionView CollectionView { get; }
	bool IsEmpty { get; }
	void EnsureInitialized();
	void Update(string filePath);
	void Remove(string filePath);
	void ClearAllRecords();
	void Shutdown();
}

/// <summary>
/// 最近文件：命令行直接打开表格时延后到首屏空闲帧再启动磁盘加载与 FileSystemWatcher，零抢占首屏启动时间；
/// 写盘异步串行化，跨进程用命名 Mutex 保护；忽略自身写入触发的文件监视事件。
/// </summary>
internal sealed class RecentFilesService : BindableBase, IRecentFilesService {
	private const int MaxRecords = 20;

	public static RecentFilesService Instance { get; } = new();

	public string FilePath => AppFolderConfig.Instance.RecentFilesConfigFilePath;

	private readonly object listLock = new();
	private readonly SemaphoreSlim ioGate = new(1, 1);
	private FileSystemWatcher? watcher;
	private Timer? watcherDebounce;
	private long lastSelfWriteTicks;
	private int initialized;
	private int isDirty;
	private Mutex? fileMutex;

	public ObservableCollection<RecentFileItemModel> List { get; } = [];
	public ICollectionView CollectionView { get; }

	public bool IsEmpty => List.Count == 0;

	private RecentFilesService() {
		BindingOperations.EnableCollectionSynchronization(List, listLock, CollectionAccessCallback);
		List.CollectionChanged += List_CollectionChanged;

		CollectionView = CollectionViewSource.GetDefaultView(List);
		CollectionView.SortDescriptions.Add(new SortDescription(nameof(RecentFileItemModel.DateTime), ListSortDirection.Descending));

		// 若启动时无命令行文件（直接展示欢迎主页），立即异步加载最近文件；否则延后到首屏 ApplicationIdle
		if (!Program.HasInitialFileArgs) {
			EnsureInitialized();
		}
	}

	public void EnsureInitialized() {
		if (Interlocked.Exchange(ref initialized, 1) != 0) {
			return;
		}
		_ = Task.Run(() => {
			LoadFromFileSafe();
			StartWatcherSafe();
		});
	}

	private void StartWatcherSafe() {
		try {
			AppFolderConfig.Instance.EnsureDataFolder();
			string? dir = Path.GetDirectoryName(FilePath);
			if (string.IsNullOrEmpty(dir)) {
				return;
			}
			FileSystemWatcher fsw = new() {
				Path = dir,
				Filter = Path.GetFileName(FilePath),
				NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
			};
			fsw.Changed += Watcher_Changed;
			fsw.Renamed += Watcher_Changed;
			fsw.Created += Watcher_Changed;
			fsw.EnableRaisingEvents = true;
			watcher = fsw;
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		}
	}

	public void Shutdown() {
		try {
			if (Volatile.Read(ref isDirty) != 0) {
				SaveToFileSafe();
			}
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		} finally {
			watcher?.Dispose();
			watcher = null;
			watcherDebounce?.Dispose();
			watcherDebounce = null;
			fileMutex?.Dispose();
			fileMutex = null;
		}
	}

	private Mutex GetOrCreateMutex() {
		Mutex? existing = fileMutex;
		if (existing is not null) {
			return existing;
		}
		Mutex created = new(false, @$"Local\RainbowWolfer_{AppConfig.AppName}_RecentFilesMutex");
		Mutex? prev = Interlocked.CompareExchange(ref fileMutex, created, null);
		if (prev is not null) {
			created.Dispose();
			return prev;
		}
		return created;
	}

	private void List_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) {
		RaisePropertyChanged(nameof(IsEmpty));
	}

	private void CollectionAccessCallback(IEnumerable collection, object context, Action accessMethod, bool writeAccess) {
		lock (listLock) {
			accessMethod();
		}
	}

	private void Watcher_Changed(object sender, FileSystemEventArgs e) {
		if (Environment.TickCount64 - Interlocked.Read(ref lastSelfWriteTicks) < 1000) {
			return;
		}
		watcherDebounce?.Dispose();
		watcherDebounce = new Timer(_ => LoadFromFileSafe(), null, 200, Timeout.Infinite);
	}

	private void LoadFromFileSafe() {
		ioGate.Wait();
		bool mutexTaken = false;
		Mutex mutex = GetOrCreateMutex();
		try {
			try {
				mutexTaken = mutex.WaitOne(2000);
			} catch (AbandonedMutexException) {
				mutexTaken = true;
			}

			for (int attempt = 0; attempt < 5; attempt++) {
				try {
					if (!File.Exists(FilePath)) {
						return;
					}
					using FileStream stream = new(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
					List<RecentFileItemModel>? items = JsonSerializer.Deserialize(stream, AppJsonContext.Default.ListRecentFileItemModel);
					lock (listLock) {
						// 合并启动期已刚打开的新记录，避免后台首次读盘冲掉刚打开的文件
						Dictionary<string, RecentFileItemModel> merged = new(StringComparer.OrdinalIgnoreCase);
						foreach (RecentFileItemModel existingItem in List) {
							merged[existingItem.FilePath] = existingItem;
						}
						foreach (RecentFileItemModel diskItem in items ?? []) {
							if (!merged.TryGetValue(diskItem.FilePath, out RecentFileItemModel? cur) || diskItem.DateTime > cur.DateTime) {
								merged[diskItem.FilePath] = diskItem;
							}
						}

						List.Clear();
						foreach (RecentFileItemModel item in merged.Values.OrderByDescending(x => x.DateTime).Take(MaxRecords)) {
							List.Add(item);
						}
					}
					return;
				} catch (IOException) {
					Thread.Sleep(80);
				} catch (JsonException je) {
					Debug.WriteLine(je);
					return;
				}
			}
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		} finally {
			if (mutexTaken) {
				mutex.ReleaseMutex();
			}
			ioGate.Release();
		}
	}

	private void SaveToFileSafe() {
		ioGate.Wait();
		bool mutexTaken = false;
		Mutex mutex = GetOrCreateMutex();
		try {
			try {
				mutexTaken = mutex.WaitOne(2000);
			} catch (AbandonedMutexException) {
				mutexTaken = true;
			}
			AppFolderConfig.Instance.EnsureDataFolder();
			List<RecentFileItemModel> snapshot;
			lock (listLock) {
				snapshot = [.. List];
			}
			byte[] utf8Json = JsonSerializer.SerializeToUtf8Bytes(snapshot, AppJsonContext.Default.ListRecentFileItemModel);
			string tempPath = FilePath + ".tmp";
			Interlocked.Exchange(ref lastSelfWriteTicks, Environment.TickCount64);
			File.WriteAllBytes(tempPath, utf8Json);
			File.Move(tempPath, FilePath, overwrite: true);
			Interlocked.Exchange(ref lastSelfWriteTicks, Environment.TickCount64);
			Interlocked.Exchange(ref isDirty, 0);
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		} finally {
			if (mutexTaken) {
				mutex.ReleaseMutex();
			}
			ioGate.Release();
		}
	}

	private void SaveInBackground() {
		Interlocked.Exchange(ref isDirty, 1);
		EnsureInitialized();
		_ = Task.Run(() => {
			LoadFromFileSafe();
			SaveToFileSafe();
		});
	}

	public void Update(string filePath) {
		lock (listLock) {
			RecentFileItemModel? existing = List.FirstOrDefault(x => string.Equals(x.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
			if (existing is not null) {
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
