---
name: reference-typed-ui-object-service
description: >-
  TypedUIObjectService 完整 API 参考与服务对比。当在 SimpleExcelViewer 中需要从 ViewModel
  安全访问 View 实例或命名控件、区分 ViewModel 服务与 Autofac 容器服务时自动加载。
---

# TypedUIObjectService 参考（SimpleExcelViewer）

## 服务类型对比

| 类型 | 继承 `ServiceBase` | 实现 `ISingletonDependency` | 注册方式 | 获取方式 | 需要 `.As<T>()` |
|---|---|---|---|---|---|
| Autofac 容器服务 | 否 | 是 | Autofac 自动扫描 | Primary Constructor 构造函数注入 | 否 |
| ViewModel 服务（如 `DialogService`） | 是 | 否 | XAML `<dxmvvm:Interaction.Behaviors>` | `GetService<IDialogServiceEx>(nameof(...))` | 否 |
| **TypedUIObjectService** | 是 | 否 | XAML `<dxmvvm:Interaction.Behaviors>` | `GetService<ITypedUIObjectService>(nameof(...)).As<T>()` | **必需** |

---

## 标准用法（参考 `TabView.xaml`）

### 1. XAML 注册

```xml
<dxmvvm:Interaction.Behaviors>
	<base:TypedUIObjectService Name="UserControlService"/>
</dxmvvm:Interaction.Behaviors>
```

### 2. ViewModel 获取并转换类型

```csharp
using RW.Base.WPF.ViewModelServices;

public IUIObjectService<TabView> UserControlService =>
	GetService<ITypedUIObjectService>(nameof(UserControlService)).As<TabView>();

private void FocusTable() {
	UserControlService.Object.FocusGrid();
}
```

## 关键避坑红线

1. **严禁放入构造函数注入**：`TypedUIObjectService` 属于 DevExpress `ServiceBase`（`DependencyObject`），未在 Autofac 注册。
2. **严禁在后台线程调用**：`GetService<T>()` 底层会触发 `DependencyObject.VerifyAccess()`，跨线程调用必抛 `InvalidOperationException`。
3. **必须调用 `.As<T>()`**：转换成目标 `FrameworkElement` / `UserControl` 强类型接口 `IUIObjectService<T>` 后再访问 `.Object`。
