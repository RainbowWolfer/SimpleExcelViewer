---
name: add-view
description: >-
  在 SimpleExcelViewer 客户端中新建一个 View + ViewModel 对。
  当用户需要添加新的子视图或面板时使用。
---

# 新建 View + ViewModel（SimpleExcelViewer）

## 命名约定

- `Xxx` = 功能名称（不含 `View` 后缀），例如 `Main`、`Tab`、`ColumnStats`
- View 文件：`SimpleExcelViewer/Views/XxxView.xaml`
- ViewModel 类：`XxxViewModel`（**严禁**命名成 `XxxViewViewModel`）

---

## Step 1 — 代码文件（`XxxView.xaml.cs`）

视图不庞大时，直接将 `XxxViewModel` 写在 `XxxView.xaml.cs` 同文件末尾；逻辑复杂时再拆分到 `SimpleExcelViewer/ViewModels/`：

```csharp
using DevExpress.Mvvm;
using System.Windows.Controls;

namespace SimpleExcelViewer.Views;

public partial class XxxView : UserControl {
	public XxxView() {
		InitializeComponent();
	}
}

internal class XxxViewModel : ViewModelBase {
	public string Title {
		get => GetProperty(() => Title);
		set => SetProperty(() => Title, value);
	}

	private DelegateCommand? refreshCommand;
	public IDelegateCommand RefreshCommand => refreshCommand ??= new(Refresh);
	private void Refresh() {
	}
}
```

---

## Step 2 — 视图文件（`XxxView.xaml`）

```xml
<UserControl
	x:Class="SimpleExcelViewer.Views.XxxView"
	xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
	xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
	xmlns:base="RW.Base.WPF"
	xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
	xmlns:dxmvvm="http://schemas.devexpress.com/winfx/2008/xaml/mvvm"
	xmlns:icons="http://schemas.rainbowwolfer.com/icons"
	xmlns:local="clr-namespace:SimpleExcelViewer.Views"
	xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
	xmlns:vms="clr-namespace:SimpleExcelViewer.ViewModelServices"
	xmlns:wpf="RW.Common.WPF"
	d:Background="White"
	d:DataContext="{d:DesignInstance Type=local:XxxViewModel}"
	d:DesignHeight="450"
	d:DesignWidth="800"
	DataContext="{base:DISource Type=local:XxxViewModel}"
	mc:Ignorable="d">

	<dxmvvm:Interaction.Behaviors>
		<base:DispatcherServiceEx/>
		<vms:MessageBoxServiceEx/>
	</dxmvvm:Interaction.Behaviors>

	<Grid>
	</Grid>

</UserControl>
```

## 检查清单

- [ ] ViewModel 继承 `DevExpress.Mvvm.ViewModelBase`
- [ ] XAML 设置 `DataContext="{base:DISource Type=local:XxxViewModel}"` 与 `d:DataContext`
- [ ] 图标统一使用 `<icons:IconView .../>` 或 `{icons:Icon ...}`
- [ ] 严禁在后台线程调用 `GetService<T>()`（后台回 UI 统一用 `Application.Current?.Dispatcher`）
- [ ] 构建后通过 `wpf_get_binding_errors` 确认 **0 绑定错误**
