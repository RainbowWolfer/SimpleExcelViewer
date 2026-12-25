---
name: add-service
description: >-
  在 SimpleExcelViewer 客户端中新建一个无容器静态单例 Service（零反射启动，按需结合 AppJsonContext 编译期 JSON 源生成）。
  当用户需要添加新的配置服务、缓存服务或全局状态管理服务时使用。
---

# 新建客户端 Service（SimpleExcelViewer 无容器模式）

本项目为追求极致首屏启动速度，采用**无 IoC 容器、零启动期反射**架构。所有全局业务服务统一放在 `SimpleExcelViewer/Services/` 目录下，使用静态单例 `XxxService.Instance` 暴露。

---

## 标准写法模板

### 1. 常规轻量单例 Service

```csharp
namespace SimpleExcelViewer.Services;

public interface IXxxService {
	void Execute();
}

internal sealed class XxxService : IXxxService {
	public static XxxService Instance { get; } = new();

	private XxxService() {
	}

	public void Execute() {
	}
}
```

### 2. 带 JSON 持久化的配置 Service（`System.Text.Json` 源生成）

1. 在 `SimpleExcelViewer/Services/AppJsonContext.cs` 上追加 `[JsonSerializable(typeof(XxxConfigModel))]`（**严禁**引入 `Newtonsoft.Json` 或反射式 `JsonSerializer.Deserialize<T>`）。
2. 读盘采用按需懒加载（或首屏 `DispatcherPriority.ApplicationIdle` 延后初始化），写盘先写 `.tmp` 再原子 `File.Move(..., overwrite: true)`：

```csharp
using SimpleExcelViewer.Configs;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SimpleExcelViewer.Services;

public sealed class XxxConfigModel {
	public bool Enabled { get; set; } = true;
}

internal sealed class XxxConfigService {
	public static XxxConfigService Instance { get; } = new();

	private XxxConfigModel? model;
	public XxxConfigModel Model => model ??= Load();

	private XxxConfigService() {
	}

	private static XxxConfigModel Load() {
		try {
			string path = Path.Combine(AppFolderConfig.Instance.DataFolder, "XxxConfig.json");
			if (!File.Exists(path)) {
				return new XxxConfigModel();
			}
			using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			return JsonSerializer.Deserialize(stream, AppJsonContext.Default.XxxConfigModel) ?? new XxxConfigModel();
		} catch (Exception ex) {
			Debug.WriteLine(ex);
			return new XxxConfigModel();
		}
	}

	public void Save() {
		try {
			AppFolderConfig.Instance.EnsureDataFolder();
			string path = Path.Combine(AppFolderConfig.Instance.DataFolder, "XxxConfig.json");
			string temp = path + ".tmp";
			File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(Model, AppJsonContext.Default.XxxConfigModel));
			File.Move(temp, path, overwrite: true);
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		}
	}
}
```

## 注意事项

- **不阻塞首屏铁律**：非首屏必需的文件监听（`FileSystemWatcher`）、历史记录或性能计数器必须按需懒加载，或在 `App.OnStartup` 的 `DispatcherPriority.ApplicationIdle` 回调中触发初始化；需要在退出时释放句柄/刷盘的服务，在 `App.TotalShutdown()` 中显式调用 `Shutdown()`。
- **防事件泄漏**：若单例服务暴露 `event`，任何在单标签页（`TabItemViewModel` / `TabView`）内订阅该事件的对象**必须**在 `Dispose()` 中显式退订。
