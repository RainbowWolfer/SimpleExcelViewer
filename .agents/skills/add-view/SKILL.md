---
name: add-view
description: >-
  在 SimpleExcelViewer 客户端中新建一个零第三方 MVVM 依赖的 View + ViewModel 对。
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
using SimpleExcelViewer.Mvvm;
using System.Windows.Controls;

namespace SimpleExcelViewer.Views;

public partial class XxxView : UserControl {
	public XxxView() {
		InitializeComponent();
		DataContext = new XxxViewModel();
	}
}

internal class XxxViewModel : BindableBase {
	public string Title {
		get => GetValue<string>() ?? string.Empty;
		set => SetValue(value);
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
	xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
	xmlns:icons="clr-namespace:RW.Icons"
	xmlns:local="clr-namespace:SimpleExcelViewer.Views"
	xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
	xmlns:wpf="RW.Common.WPF"
	d:Background="White"
	d:DataContext="{d:DesignInstance Type=local:XxxViewModel}"
	d:DesignHeight="450"
	d:DesignWidth="800"
	mc:Ignorable="d">

	<Grid>
	</Grid>

</UserControl>
```

## 检查清单

- [ ] ViewModel 继承 `SimpleExcelViewer.Mvvm.BindableBase`，属性采用 `[CallerMemberName]` `GetValue<T>()` / `SetValue(value)`
- [ ] code-behind 构造函数在 `InitializeComponent();` 后显式设置 `DataContext = new XxxViewModel();`（XAML 仅保留 `d:DataContext`）
- [ ] 窗口/控件生命周期事件（如 `Loaded`、`PreviewDrop`）直接走原生 WPF 事件处理函数转发给 ViewModel，不引入任何反射 Behavior 库
- [ ] 图标统一使用 `<icons:IconView .../>` 或 `{icons:Icon ...}`（若引用了尚未入库的新图标，执行 `Scripts/Sync Icons.ps1` 从 `RW.Icons` 同步），字号遵守正偶数阶梯
- [ ] 构建后通过 `wpf_get_binding_errors` 确认 **0 绑定错误**
