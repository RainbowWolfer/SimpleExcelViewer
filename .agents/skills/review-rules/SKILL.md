---
name: review-rules
description: >-
  仅在用户明确点名 review-rules 或明确要求检查代码合规性、违反 rules 自查时加载，日常开发不要自动触发。
  对照 SimpleExcelViewer 的 AGENTS.md、.editorconfig、extend-table-engine 零分配渲染红线、偶数字号阶梯与 RW.Icons v2.0 规范逐项审查代码并给出修复方案。
---

# 代码规则与性能红线合规审查（SimpleExcelViewer）

对照本项目根目录 `AGENTS.md`、`.editorconfig` 及 `.agents/skills/extend-table-engine/SKILL.md`，逐条审查目标代码，输出分级违规清单与修复代码。

---

## 执行流程

### Step 1 — 确认审查范围

审查目标通常为以下之一（不明确时先向用户确认）：
- 当前 `git diff`（工作区与暂存区变更）
- 用户指定的具体 `.cs` / `.xaml` / `.iss` / `.ps1` 文件

### Step 2 — 逐维度系统检查

| 审查维度 | 核心必查项 |
| :--- | :--- |
| **1. C# 语法与 `.editorconfig`** | Tab 缩进（宽度 4）+ CRLF + UTF-8 无 BOM；文件级 `namespace`；**K&R 同行左花括号**；**禁止 `var`**（须显式声明局部变量类型，配合 `new(...)` 与 `[]`）；`is null` / `is not null`；火后即忘 `Dispatcher.BeginInvoke` 写 `_ = ...`；单文件发布访问 `Assembly.Location` 须标注 `[UnconditionalSuppressMessage("SingleFile", "IL3000:...")]`。 |
| **2. 零分配渲染与解析热路径** | `FastWpfGrid` 严禁将 `FastGridCell` 退化为引用类型或恢复 `List<Block>`；`RenderCellCore` / `DrawStringContext` 内严禁 `string.Split` 或字符串拼接分配（必须用 `ReadOnlySpan<char>`）；`RenderGrid()` 每帧仅获取 1 次 `BitmapContext` 向下透传；后台解析进度通知必须按 `>= 60ms` 时间节流并通过 `Application.Current?.Dispatcher?.BeginInvoke(DispatcherPriority.Background, ...)` 回 UI；`TabItemViewModel.Dispose()` 必须退订全局事件并释放 `WriteableBitmap`。 |
| **3. WPF 布局、字号与触屏** | **偶数字号阶梯**：所有 `FontSize` 与图标尺寸必须为正偶整数（`10 / 12 / 14 / 16 / 18 / 20 / 24 / 28`），严禁奇数或 `.5` 小数字号；从 `OriginalSource` / `FocusedElement` 向上遍历必须用 `ViewHelper.GetParent`；动态文件名/列名放入 `MenuItem`、`CheckBox`、`Label`、`Button` 必须套 `<TextBlock Text="{Binding ...}"/>` 防 `_` 吞字；`gong-wpf-dragdrop` 列表须设 `MinimumHorizontalDragDistance="10"` / `MinimumVerticalDragDistance="10"`；禁止 `Loaded`/`Resize` 同步 `Dispatcher.Invoke` 与运行时改 `Window.ResizeMode`。 |
| **4. 图标与主题资源** | 统一使用内嵌 `RW.Icons` 子集（`xmlns:icons="clr-namespace:RW.Icons"`，常规 `<icons:IconView/>`、菜单 `{icons:Icon ...}`），新增/删除图标须从本机 `RW.Icons` 仓库通过 `Scripts/Sync Icons.ps1` 同步（`Sync Icons.ps1 -CheckOnly` 通过，严禁重新引入全量 `RW.Icons.dll` NuGet 包）；严禁 `.ttf` 字体图标或 `&#xExxx;`；颜色画刷走 `Themes/Light.xaml` & `Dark.xaml` `DynamicResource` 键，禁止散落硬编码深浅色失效色值；品牌 Logo 不得混用为文件项图标。 |
| **5. 无容器零反射启动、探针隔离与脚本** | 严禁重新引入 `Autofac`、`Mapster`、`Newtonsoft.Json`、`DevExpressMvvm`、`RW.Base.WPF`、`{DISource}` 或 `Expression<Func<T>>` 属性通知（全局服务一律走 `XxxService.Instance`，配置走 `AppJsonContext` 编译期源生成，MVVM 走内置 `SimpleExcelViewer.Mvvm`，弹窗走静态 `DialogService.ShowDialog<T>` / `AppMessageBox`，View/Dialog 在 code-behind `DataContext = new ...`）；`MAX.MCP.*` 探针引用与 `App.Mcp.cs` 必须严格隔离在 `Debug` 条件内，`Release` 零残留；无 BOM 的 `.ps1` 构建脚本须保持 100% 纯 ASCII。 |

### Step 3 — 输出分级报告

```markdown
## 规则合规检查报告

共发现 **N** 项违规。

| # | 严重度 | 维度 | 位置 | 问题 | 修复方案 |
| :- | :---: | :--- | :--- | :--- | :--- |
| 1 | 🔴 高 | 零分配热路径 | `FastGridControl_Render.cs:L120` | 渲染帧内调用了 `string.Split` | 改为 `ReadOnlySpan<char>` 切片循环 |
| 2 | 🟡 中 | 偶数字号 | `XxxDialog.xaml:L34` | 使用了奇数字号 `FontSize="13"` | 改为 `FontSize="12"` 或 `14` |
```

- 🔴 **高**：破坏渲染/解析零分配红线、引发运行时异常/绑定错误/吞字、泄漏内存或污染 Release 产物。
- 🟡 **中**：违反编码风格、偶数字号阶梯、硬编码颜色或缺少多语言热切换键。
- 🟢 **低**：可简化的目标类型 `new(...)` / 集合表达式 `[]` 等纯代码整洁项。

### Step 4 — 确认后安全修复与验证

询问用户是否自动修复：
1. 纯语法/样式/字号修复保持原有业务语义不变；若某项修复可能影响运行行为，先列出方案经确认后再改。
2. 修复完成后执行 `dotnet build SimpleExcelViewer.slnx -c Debug -warnaserror` 与 `dotnet test SimpleExcelViewer.slnx -c Debug` 确认 **0 警告、0 错误**。
