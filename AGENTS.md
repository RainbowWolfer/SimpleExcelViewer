# SimpleExcelViewer — 项目开发约定（Gemini / Antigravity）

> **当前阶段：** 本地开发
> 合法值（仅改上一行）：`本地开发` | `交付` | `后续维护`。`本地开发` 允许大胆重构与清理无用代码；`交付` / `后续维护` 默认稳态修 bug，除非用户明确要求大改。

本文件为 `SimpleExcelViewer` 最高优先级编码与性能架构速查。需要专项操作流程时，按需加载 `.agents/skills/` 中的项目级 Skill 及本机全局 Skill。

---

## 1. 核心定位与目录结构

- **核心哲学**：**以最快速度将表格文件首屏展示到屏幕上为第一优先级**（Instant First-Paint + 后台多核 SIMD 满血追平 + 零堆分配位图光栅化渲染）。一切架构演进与新功能严禁在渲染帧或百万行解析热路径引入逐格/逐行堆对象分配或跨线程 UI 通知风暴。
- **技术栈**：`.NET 10.0-windows`（C# 14）WPF、**零框架反射极速启动架构**（自定义 `Program.Main` 零毫秒文件预读 + 内置零表达式树 `SimpleExcelViewer.Mvvm` + 静态单例服务 `XxxService.Instance` + `System.Text.Json` `AppJsonContext` 编译期源生成序列化 + 内嵌按需子集 `RW.Icons`，零 Autofac / Mapster / Newtonsoft.Json / DevExpressMvvm）、`RW.Common`、`RW.Common.WPF`、`ExcelDataReader`（`v3.9.0`）、`gong-wpf-dragdrop`（`v4.0.0`）。
- **双工程 + 测试与基准结构**：
  - `SimpleExcelViewer/`：主客户端工程。
    - `Interfaces/ITableData.cs`：`ITableBook`（工作簿）、`ITableData`（单表数据）与 `TableOpenOptions` / `TableLoadStatus` 只读流式契约。
    - `Models/`：`TableBookLoader` / `TableBookPrefetcher`（启动并发预读、首屏抢跑、后台多核调度与尾随追加）、`MemoryMappedByteSource`（大文件非独占只读虚拟内存映射 + 64 路缓存行对齐引用计数防并发解绑）、`TextEncodingDetector`（BOM / SIMD UTF-8 / UTF-16 / UTF-32 / GB18030 / Shift-JIS / Windows-1252 多候选打分与分隔符嗅探）、`FastDelimitedTableData`（64 位 `ulong` 扁平页式切片 + 只读 `MemoryMappedFile` 零拷贝多窗口寻址突破 2 GiB 边界 + 稀疏超宽行溢出表 + `SearchValues<byte>` 多核 RFC 4180 解析）、`ExcelBookLoader` / `StringPageTableData`（单次打开流式首屏 + 多 Sheet 并行抢占 + `ExcelNumberFormat` 格式还原）、`JsonLinesBookLoader`（`Utf8JsonReader` 零拷贝映射滑动窗口 + UTF-8 键名零分配匹配 + 短 ASCII 字符串去重池）、`TableSearch`（多核搜索计数、稳定排序、过滤与 `NonBacktracking` 安全正则）、`TableTextExporter`（多格式复制与 CSV 视图导出）、`TableModel`（逻辑列映射、行映射、转置、列对齐推断与高亮染色）。
    - `Icons/`（内嵌 `RW.Icons v2.0` 按需子集运行时 + `Icons/Svg/` 原始 SVG 子集 + `Icons/Generated/` 预编译 `IconNameEnum.g.cs` 与紧凑 `Icons.bin`）、`Localization/`（`LocalizationManager` + `Strings` 中英即时热切换）、`Mvvm/`（零依赖 `[CallerMemberName]` `BindableBase` 与 `DelegateCommand` / `AsyncCommand`）、`Services/`（含 `AppJsonContext` 编译期源生成 JSON、`ThemeManager` 浅色/深色/跟随系统热切换、`SessionService` 会话记忆与静态单例业务服务）、`Views/`、`ViewModels/`、`ViewModelServices/`（静态 `DialogService` 与 `AppMessageBox`）、`Controls/`、`Resources/`（`Themes/Light.xaml`、`Themes/Dark.xaml`、`Generic.xaml`）。
  - `FastWpfGrid/`：自绘虚拟化只读表格引擎（基于 `max-fast-wpf-grid 1.3.3` 裁剪并做零分配光栅化加速与多点触控支持，**0 外部 NuGet 包依赖**）。
  - `SimpleExcelViewer.Tests/`（xUnit 回归测试）与 `SimpleExcelViewer.Benchmarks/`（50 万行首屏与吞吐基准）。
  - `Installer/` 与 `Scripts/`：Inno Setup 7 多语言原生 `x64` / `ARM64` 安装与高 DPI 自定义卸载脚本（`Common.iss`、`SimpleExcelViewer.iss`、`CodeDependencies.iss`、`Build Installer.bat`）及四包发布矩阵构建脚本（`Scripts/Build Release Matrix.ps1`）。
  - `docs/` 与 `.github/workflows/`：中英双语 GitHub Pages 静态官网及 CI、自动四包发版与 Pages 部署流水线。
- **内部库本地源码路径**（查 API 先看源码，勿凭空编造签名）：
  - `LIBS_ROOT      = C:\Users\RainbowWolfer\source\repos\`
  - `RW_COMMON_ROOT = {LIBS_ROOT}RW.Common\`（含 `RW.Common` / `RW.Common.WPF`）
  - `RW_ICONS_ROOT  = {LIBS_ROOT}RW.Icons\Icons\RW.Icons\`
  - 本地离线包统一放于项目根目录 `./Nugets/`，版本在根目录 `Directory.Build.props` 集中声明。

---

## 2. 编码、性能与架构铁律

### C# 与编辑器硬约束（对齐 `.editorconfig`）
- **Tab 缩进（宽度 4）+ CRLF + UTF-8 无 BOM**、文件级 `namespace`、不加冗余 `this.`。
- **K&R 同行左花括号**（`csharp_new_line_before_open_brace = none`）：类、方法、控制流的 `{` 均在同一行末尾。
- **禁止使用 `var`**：局部变量一律显式声明类型（配合目标类型 `new(...)` 与集合表达式 `[]`）。
- null 判断优先使用 `is null` / `is not null`；编译门禁保持 **0 Warnings, 0 Errors**。
- `Debug` 配置通过 `App.Mcp.cs` 自托管双 WPF MCP 探针（`MAX.MCP.WpfProbe` + `MAX.MCP.WpfVisualTreeInspector`），`Release` 产物必须保持 **0 探针 DLL 残留**。

### 表格渲染与解析性能红线（必守）
1. **渲染帧零堆分配**：`FastWpfGrid` 单元格统一使用值类型 `readonly struct FastGridCell`，**严禁**恢复引用类型单元格对象或 `List<Block>`，**严禁**在 `RenderCellCore` / `DrawStringContext` 中调用 `string.Split('\n')`（必须用 `ReadOnlySpan<char>` 切片）。
2. **单次 `BitmapContext` 直通**：`RenderGrid()` 每帧仅获取 1 次 `BitmapContext` 并向下透传至 `ClearContext` / `DrawRectangleContext` / `FillRectangleContext` / `DrawStringContext`，禁止在单格绘制内重复调用 `WriteableBitmap.GetBitmapContext()`。
3. **后台解析进度节流与无打断刷新**：大文件后台解析向 UI 汇报进度与 `RowsChanged` 必须按时间节流（`>= 60ms`），回 UI 线程统一使用 `Application.Current?.Dispatcher?.BeginInvoke(DispatcherPriority.Background, ...)`。
4. **生命周期与防泄漏**：所有订阅全局单例事件（如 `IRegexConfigService.RegexConfigChanged`）的标签页对象必须在 `TabItemViewModel.Dispose()` 中退订，并调用 `TabView.DisposeGrid()` 释放 `WriteableBitmap` 非托管缓冲。

### WPF MVVM 与零依赖启动约定
- **无容器静态服务与配置源生成**：严禁重新引入 Autofac、Mapster、`Newtonsoft.Json`、`DevExpressMvvm` 或程序集反射扫描；全局服务统一采用 `XxxService.Instance` 静态单例（非首屏必需的后台监听/IO 延后到 `DispatcherPriority.ApplicationIdle` 或按需加载），本地 JSON 配置模型统一在 `Services/AppJsonContext.cs` 注册 `[JsonSerializable]` 源生成。
- **内置轻量 MVVM 与弹窗调用**：ViewModel 继承 `SimpleExcelViewer.Mvvm.BindableBase`（属性统一用 `[CallerMemberName]` `GetValue<T>()` / `SetValue(value)` 或 `SetField(ref field, value)`，严禁引入 `Expression<Func<T>>` 反射属性）；命令使用 `SimpleExcelViewer.Mvvm.DelegateCommand` / `AsyncCommand`；打开弹窗直接调用静态泛型 `DialogService.ShowDialog<XxxDialog>(this, parameter)` / `ShowOKCancel<XxxDialog>(...)`，确认提示框使用 `AppMessageBox`，文件选择使用原生 `Microsoft.Win32.OpenFileDialog` / `SaveFileDialog`。
- **View / ViewModel 命名与绑定**：功能名 `Xxx` 不含 `View` 后缀 → `XxxView.xaml` + `XxxViewModel`（在 code-behind 构造函数中 `InitializeComponent(); DataContext = new XxxViewModel();`）；对话框 `XxxDialog.xaml` + `XxxDialogViewModel`（继承 `DialogViewModelOk<T>` / `DialogViewModelOkCancel<T>`，配 `Style="{StaticResource DialogStyle}"`，详见 `add-dialog` skill）。
- **主窗口关闭**：走 `App.Instance.TotalShutdown()`；从 `OriginalSource` / `FocusedElement` 向上找父控件必须使用 `RW.Common.WPF.Helpers.ViewHelper.GetParent`（如排除输入框后响应全局快捷键）。
- **触屏与拖拽兼容**：启用 `gong-wpf-dragdrop` 的列表必须显式设置 `dd:DragDrop.MinimumHorizontalDragDistance="10"`、`dd:DragDrop.MinimumVerticalDragDistance="10"` 及 `ScrollViewer.PanningMode="VerticalOnly"`。
- **动态文本防吞下划线**：文件名、列名等可能含 `_` 的动态文本绑定到 `MenuItem`、`CheckBox`、`Label`、`Button` 时，必须用 `<TextBlock Text="{Binding ...}"/>` 承载，防止首个 `_` 被识别为 `AccessKey` 助记符吞掉。

---

## 3. 图标系统（内嵌 `RW.Icons` 按需子集）

- **唯一上游源与同步机制**：本项目不引用全量 7 MB 的 `RW.Icons.dll`，而是将用到的图标源文件与紧凑二进制内嵌在 `SimpleExcelViewer/Icons/` 中。**凡需查找、新增、更换或升级图标，仍一律前往本机 `C:\Users\RainbowWolfer\source\repos\RW.Icons\Icons\Svg\` 检索，并在修改代码后执行 `Scripts/Sync Icons.ps1` 自动提取 SVG 与重编译 `Icons.bin`**（详见 `sync-icons` skill）。
- **XAML 命名空间**：`xmlns:icons="clr-namespace:RW.Icons"`（同程序集内嵌，默认 `IconView` 样式已内置于 `Resources/Generic.xaml`）。
- **使用规范**：
  - 常规界面使用 `<icons:IconView Icon="Search_Regular" FontSize="14"/>`（未设尺寸时默认 `24px` 像素网格居中）或多色图标 `ErrorCircle_Color`。
  - 菜单项统一使用 `Icon="{icons:Icon FolderOpen_Regular}"`（默认命中 `16px` 锐利网格，不撑大菜单项）。
  - 软件品牌 Logo（`AppLogoControl` / `Icon.ico`）仅用于窗口标题栏、主页空状态徽标与“关于”弹窗；最近文件列表、文件标签页统一按文件扩展名使用 `RW.Icons` 类型图标。
  - **严禁**引入 `.ttf` 字体图标文件、手写 `&#xExxx;` Unicode 字符或绕过 `RW.Icons` 手拼野生路径。
