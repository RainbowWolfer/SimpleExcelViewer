---
name: add-service
description: >-
  在 SimpleExcelViewer 客户端中新建一个带接口的 Service，并通过 Autofac 自动注册。
  当用户需要添加新的配置服务、缓存服务或全局状态管理服务时使用。
---

# 新建客户端 Service（SimpleExcelViewer）

所有全局业务服务统一放在 `SimpleExcelViewer/Services/` 目录下。

## 根据生命周期选择实现接口

| 需求 | 实现接口 |
|---|---|
| 单例，无需启动期初始化 | `ISingletonDependency` |
| 单例，需要异步启动初始化 | `IAppInitializeAsync`（自带单例注册与 `IPriority`） |
| 单例，需要同步启动初始化 | `IAppInitialize`（自带单例注册与 `IPriority`） |
| 单例，需要在应用退出时清理/持久化 | 叠加 `IAppClosedHandler` |
| JSON 配置文件持久化服务 | 继承 `JsonSettingsServiceBase<TModel>` + `ISingletonDependency` |

---

## 标准写法模板

### 1. 常规单例 Service

```csharp
using RW.Base.WPF.DependencyInjections;

namespace SimpleExcelViewer.Services;

public interface IXxxService {
	void Execute();
}

internal class XxxService : IXxxService, ISingletonDependency {
	public void Execute() {
	}
}
```

### 2. 带启动异步初始化与退出清理的 Service

```csharp
using RW.Base.WPF.Interfaces;
using SimpleExcelViewer.Configs;

namespace SimpleExcelViewer.Services;

public interface IXxxService {
}

internal class XxxService(AppFolderConfig folderConfig) : IXxxService, IAppInitializeAsync, IAppClosedHandler {
	int IPriority.Priority => 0;
	string IAppInitializeAsync.Description => "Initializing Xxx Service";

	int IAppClosedHandler.Priority => 0;
	string IAppClosedHandler.Description => "Closing Xxx Service";

	async Task IAppInitializeAsync.AppInitializeAsync(IStatusReport statusReport) {
		await Task.CompletedTask;
	}

	void IAppClosedHandler.AppClosed(AppCloseParameter parameter) {
		// 退出时释放句柄或落盘数据
	}
}
```

## 注意事项

- 实现 `ISingletonDependency` / `IAppInitialize*` / `IAppClosedHandler` 的类型在启动时由 `_DllLoader` 扫描 `SimpleExcelViewer` 程序集交由 Autofac **自动注册**，无需在 `_IoCInitializer` 手动重复注册（除非是 `App` 构造期在容器建立前提前实例化的 `AppSettingsService`）。
- 接口声明为 `public`，实现类声明为 `internal` 并优先使用 Primary Constructor 注入依赖。
- 若单例服务暴露 `event`，任何在单标签页（`TabItemViewModel`）内订阅该事件的对象**必须**在 `Dispose()` 中显式退订，防止关闭标签页后内存泄漏。
