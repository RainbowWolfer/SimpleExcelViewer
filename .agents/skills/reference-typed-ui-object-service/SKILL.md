---
name: reference-typed-ui-object-service
description: >-
  TypedUIObjectService 完整 API 参考与服务对比。当在 SimpleExcelViewer 中需要从 ViewModel
  安全访问 View 实例或命名控件、区分 DevExpress ViewModel 服务与全局静态单例服务时自动加载。
---

# TypedUIObjectService 参考（SimpleExcelViewer）

## 服务类型对比

| 类型 | 继承 `ServiceBase` | 声明位置 | 获取方式 | 需要 `.As<T>()` |
|---|---|---|---|---|
| 全局静态单例服务（`Services/`） | 否 | `XxxService.Instance` | 直接访问 `XxxService.Instance` | 否 |
| ViewModel 服务（如 `DialogService`） | 是 | XAML `<dxmvvm:Interaction.Behaviors>`（`x:Name`） | `GetService<IDialogServiceEx>(nameof(...))` | 否 |
| **TypedUIObjectService** | 是 | XAML `<dxmvvm:Interaction.Behaviors>`（`x:Name`） | `GetService<ITypedUIObjectService>(nameof(...)).As<T>()` | **必需** |

---

## 标准用法（参考 `TabView.xaml`）

### 1. XAML 注册（同程序集自定义 `ServiceBase` 必须使用 `x:Name`）

```xml
<dxmvvm:Interaction.Behaviors>
	<vms:TypedUIObjectService x:Name="UserControlService"/>
</dxmvvm:Interaction.Behaviors>
```

### 2. ViewModel 获取并转换类型

```csharp
using SimpleExcelViewer.ViewModelServices;

public IUIObjectService<TabView> UserControlService =>
	GetService<ITypedUIObjectService>(nameof(UserControlService)).As<TabView>();

private void FocusTable() {
	UserControlService.Object.FocusGrid();
}
```

## 关键避坑红线

1. **必须用 `x:Name`**：`TypedUIObjectService` 定义在主程序集 `SimpleExcelViewer.ViewModelServices` 内，XAML 编译器要求用 `x:Name="..."` 而非 `Name="..."`（否则报 `MC6023`）。
2. **严禁在构造函数或后台线程调用**：`GetService<T>()` 依赖可视树 `Interaction.Behaviors` 挂载且底层触发 `DependencyObject.VerifyAccess()`，只能在 UI 线程生命周期回调或命令中使用。
3. **必须调用 `.As<T>()`**：转换成目标 `FrameworkElement` / `UserControl` 强类型接口 `IUIObjectService<T>` 后再访问 `.Object`。
