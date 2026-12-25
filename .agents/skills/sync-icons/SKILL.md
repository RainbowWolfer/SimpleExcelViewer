---
name: sync-icons
description: >-
  从本机 RW.Icons 仓库按需查找、提取并同步 SimpleExcelViewer 所用的矢量图标子集（SVG 源文件 + IconNameEnum.g.cs + 紧凑 Icons.bin）。
  当需要在 SimpleExcelViewer 中新增、更换、删除或升级图标，或编译时报 IconNameEnum 缺少某个图标枚举值时必须加载。
---

# 按需子集图标同步工作流（`RW.Icons` → `SimpleExcelViewer`）

为彻底消除全量 `RW.Icons.dll`（约 7 MB DLL / 33 MB `.nupkg` 及首帧全库解压内存开销），`SimpleExcelViewer` 采用 **项目内嵌按需子集图标架构**：
- **唯一上游图标源**：始终以本机 `C:\Users\RainbowWolfer\source\repos\RW.Icons\Icons\Svg\` 为唯一权威图标库，**严禁**手写 `&#xExxx;` 字体图标、引入 `.ttf` 或凭空手拼野生 SVG 路径。
- **本地子集目录**：
  - `SimpleExcelViewer/Icons/`：轻量零依赖运行时（`IconView`、`IconExtension`、`IconLibrary`、`IconBinaryStore`、`IconSizeEnum`，命名空间保持 `RW.Icons`）。
  - `SimpleExcelViewer/Icons/Svg/`：按上游目录结构原样保留本项目实际用到的 `.svg` 源文件（含 `12 / 16 / 20 / 24 / 28 / 32 / 48` 各光学尺寸变体）。
  - `SimpleExcelViewer/Icons/Generated/`：由同步脚本调用上游 `RW.Icons.Compiler` 预编译入库的 `IconNameEnum.g.cs` 与紧凑内嵌资源 `Icons.bin`（使 GitHub Actions 云端 CI 无需依赖本机 `RW.Icons` 即可独立构建）。

---

## 标准操作步骤（新增 / 更换 / 清理图标）

### Step 1 — 在上游 `RW.Icons` 中检索目标图标名

先在本机 `C:\Users\RainbowWolfer\source\repos\RW.Icons\Icons\Svg\` 中按关键词检索可用图标（勿凭猜测臆造枚举名）：

```powershell
Get-ChildItem "C:\Users\RainbowWolfer\source\repos\RW.Icons\Icons\Svg\Fluent\Regular\24" -Filter "*Search*.svg" | Select-Object Name
```

枚举命名规则（与 `RW.Icons` 完全一致）：
- `Icons/Svg/Fluent/{Regular|Filled|Color|Light}/{Size}/{Name}.svg` → `IconNameEnum.{Name}_{Style}`（例如 `Sparkle_Regular`、`Warning_Color`）。
- `Icons/Svg/Custom/.../{Name}.svg` → `IconNameEnum.{Name}`。

### Step 2 — 在 XAML 或 C# 中直接按原写法使用

- **同程序集 XAML 命名空间声明**：
  ```xml
  xmlns:icons="clr-namespace:RW.Icons"
  ```
  > 注意：由于图标运行时已内嵌至 `SimpleExcelViewer` 主程序集，WPF 同程序集 XAML 编译必须写 `clr-namespace:RW.Icons`（不可写外部程序集专用的 `http://schemas.rainbowwolfer.com/icons`）。
- **常规图标**：`<icons:IconView Icon="Sparkle_Regular" FontSize="16"/>`（遵守正偶数字号阶梯 `12 / 14 / 16 / 18 / 20 / 24`）。
- **菜单图标**：`<MenuItem Header="..." Icon="{icons:Icon Sparkle_Regular}"/>`（默认命中 `16px` 锐利光学网格）。
- **C# 代码**：`using RW.Icons;` → `IconNameEnum.Sparkle_Regular`。

### Step 3 — 一键运行 `Scripts/Sync Icons.ps1` 自动同步与裁剪

在仓库根目录执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "Scripts\Sync Icons.ps1"
```

该脚本会自动完成闭环：
1. 扫描 `SimpleExcelViewer/` 全部 `.cs` 与 `.xaml` 源码中引用的所有图标名（若需提前预置尚未写入代码的图标，可附加 `-ExtraIcons "Foo_Regular","Bar_Color"`）；
2. 从 `C:\Users\RainbowWolfer\source\repos\RW.Icons\Icons\Svg\` 精确复制对应图标的全部光学尺寸 `.svg` 到 `SimpleExcelViewer/Icons/Svg/`，并**自动清理已不再使用的旧 `.svg`**；
3. 调用 `RW.Icons.Compiler` 重新生成 `SimpleExcelViewer/Icons/Generated/IconNameEnum.g.cs`（自动规范化为 UTF-8 无 BOM + CRLF）与 `Icons.bin`。

### Step 4 — 编译与完整性校验

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "Scripts\Sync Icons.ps1" -CheckOnly
dotnet build SimpleExcelViewer.slnx -c Debug -warnaserror
```

确认 `0 个警告、0 个错误`，并将同步更新后的 `SimpleExcelViewer/Icons/Svg/` 与 `SimpleExcelViewer/Icons/Generated/` 一并纳入 Git 提交。
