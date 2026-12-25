---
name: add-dialog
description: >-
  在 SimpleExcelViewer 客户端中新建一个弹窗对话框，包含 Parameter record、DialogViewModel 和调用方的注册写法。
  当用户需要新建弹窗、配置对话框、信息查看框时使用。
---

# 新建弹窗对话框（SimpleExcelViewer）

## 文件组织

Dialog 的所有代码（`UserControl`、`Parameter`、`ViewModel`）写在**同一个 `.xaml.cs` 文件**中，放在 `SimpleExcelViewer/Views/Dialogs/` 目录下。

对话框基类定义在 `SimpleExcelViewer.ViewModels`（`SimpleExcelViewer/ViewModels/DialogViewModel.cs`）：

| 基类 | 适用场景 |
|---|---|
| `DialogViewModel<T>` | 自定义底部按钮（重写 `GetDialogCommands`） |
| `DialogViewModelOk<T>` | 仅含 `OK` 按钮（如信息展示弹窗） |
| `DialogViewModelOkCancel<T>` | `OK` / `Cancel` 双按钮（如设置、编辑弹窗） |

---

## Step 1 — Dialog 代码文件（`.xaml.cs`）

遵循仓库 K&R 同行左花括号 + Tab 缩进 + 显式类型规范：

```csharp
using SimpleExcelViewer.ViewModels;
using System.Windows.Controls;

namespace SimpleExcelViewer.Views.Dialogs;

public partial class XxxDialog : UserControl {
	public XxxDialog() {
		InitializeComponent();
		DataContext = new XxxDialogViewModel();
	}
}

public record class XxxDialogParameter(string InitialValue) {
	public string? Result { get; set; }
}

internal class XxxDialogViewModel : DialogViewModelOkCancel<XxxDialogParameter> {
	public string EditText {
		get => GetProperty(() => EditText);
		set => SetProperty(() => EditText, value);
	}

	protected override void OnInitialized() {
		base.OnInitialized();
		DialogTitle = Localization.L.Get("Dialog_Xxx");
		EditText = Parameter.InitialValue;
	}

	protected override bool Validate(out string message) {
		if (string.IsNullOrWhiteSpace(EditText)) {
			message = "Value cannot be empty.";
			return false;
		}
		return base.Validate(out message);
	}

	protected override bool OnConfirmed() {
		Parameter.Result = EditText;
		return base.OnConfirmed();
	}
}
```

确定时自动依次执行 `Validate` → `OnConfirmed`；校验失败会拦截关闭并弹出提示。

---

## Step 2 — Dialog 视图文件（`.xaml`）

使用 `Generic.xaml` 中定义的 `Style="{StaticResource DialogStyle}"`（已在 code-behind 构造函数赋值 `DataContext`，不依赖 DI 容器）：

```xml
<UserControl
	x:Class="SimpleExcelViewer.Views.Dialogs.XxxDialog"
	xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
	xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
	xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
	xmlns:icons="http://schemas.rainbowwolfer.com/icons"
	xmlns:local="clr-namespace:SimpleExcelViewer.Views.Dialogs"
	xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
	xmlns:wpf="RW.Common.WPF"
	d:Background="White"
	d:DataContext="{d:DesignInstance Type=local:XxxDialogViewModel}"
	Style="{StaticResource DialogStyle}"
	mc:Ignorable="d">

	<Grid Width="420" Height="260">
		<!-- 弹窗主体内容 -->
	</Grid>

</UserControl>
```

---

## Step 3 — 调用方 View（XAML）注册

在调用方 `UserControl` 的 `<dxmvvm:Interaction.Behaviors>` 中注册 `vms:DialogService`：

```xml
xmlns:dialogs="clr-namespace:SimpleExcelViewer.Views.Dialogs"
xmlns:vms="clr-namespace:SimpleExcelViewer.ViewModelServices"

<dxmvvm:Interaction.Behaviors>
	<vms:DialogService x:Name="XxxDialogService" ContentType="{x:Type dialogs:XxxDialog}"/>
</dxmvvm:Interaction.Behaviors>
```

---

## Step 4 — 调用方 ViewModel 调用

`IDialogServiceEx` 是 ViewModel 服务，通过 `GetService<IDialogServiceEx>(...)` 获取，**禁止**放进构造函数注入：

```csharp
using SimpleExcelViewer.ViewModelServices;
using SimpleExcelViewer.Views.Dialogs;

private IDialogServiceEx XxxDialogService => GetService<IDialogServiceEx>(nameof(XxxDialogService));

private DelegateCommand? openXxxCommand;
public IDelegateCommand OpenXxxCommand => openXxxCommand ??= new(OpenXxx);
private void OpenXxx() {
	XxxDialogParameter parameter = new("default");
	if (XxxDialogService.ShowOKCancel(this, parameter)) {
		string? result = parameter.Result;
	}
}
```

## 检查清单

- [ ] Parameter 使用 `record class`，构造参数传值，属性回传 `Result`
- [ ] ViewModel 继承 `DialogViewModelOkCancel<T>` / `DialogViewModelOk<T>` / `DialogViewModel<T>`
- [ ] 在 `OnInitialized()` 中设置 `DialogTitle`
- [ ] Dialog code-behind 构造函数在 `InitializeComponent();` 后显式赋值 `DataContext = new XxxDialogViewModel();`
- [ ] Dialog XAML 根节点设置 `Style="{StaticResource DialogStyle}"` 与 `d:DataContext`
- [ ] 调用方 XAML 已声明 `<vms:DialogService x:Name="XxxDialogService" .../>`，名称与 `nameof(...)` 一致
- [ ] 若含 `gong-wpf-dragdrop` 拖拽列表，已设置 `MinimumHorizontalDragDistance="10"` 与 `MinimumVerticalDragDistance="10"`
