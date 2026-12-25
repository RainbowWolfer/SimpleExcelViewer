# SimpleExcelViewer

[English](#english) | [简体中文](#简体中文)

---

<a id="english"></a>

## English

**SimpleExcelViewer** is an ultra-fast, lightweight, read-only table viewer for Windows built with **`.NET 10` (`WPF`)**. It is engineered with one uncompromising goal: **render the first screen of any table file as fast as humanly possible**, even for multi-hundred-MB or GB-scale datasets.

### Why It's Fast

- **Prefetched Instant First-Paint + Multi-Core SIMD Indexing**:
  - Starts reading CLI file headers in parallel with WPF/DI container startup, sniffs encoding & delimiter from a `512 KB` header sample via `RandomAccess.Read`, and renders the first screen in **milliseconds** (`~1 ms` warm, `~16 ms` cold on 500k-row CSVs).
  - Indexes the remaining file seamlessly in the background across all CPU cores (`Parallel.For` + hardware-accelerated `SearchValues<byte>`, reaching **`1.4+ GB/s`**) without blocking scrolling, selection, or search—with one-click **`Stop` (Interrupt & Show)** at any moment.
  - Single-instance named-pipe handoff opens subsequent files from File Explorer in milliseconds without cold-starting a new process.
- **Zero-Fragmentation 64-Bit Paged Memory Layout**:
  - Raw file bytes stay in 32 MB chunks and are indexed via flat 16,384-row pages (`ulong[PageSize * Stride]` + sparse overflow for ragged wide rows), decoding strings on demand only for visible viewport cells.
- **Zero-Allocation Bitmap Grid (`FastWpfGrid`)**:
  - Custom `WriteableBitmap` rasterizer with ClearType / grayscale glyph caching (`LockBits` + lock-free ASCII fast path), `Span<int>.Fill` SIMD scanline fills, single-lock `BitmapContext` pass-through, native Windows multi-touch pan/inertia/pinch-zoom, and value-type `readonly struct FastGridCell`.

### Key Features

- **Broad Format & Smart Encoding Support**:
  - **`.csv` / `.tsv` / `.txt`**: Full RFC 4180 compliance, multi-candidate encoding detection (**UTF-8 with/without BOM**, **GB18030 / GBK**, **Big5**, **Shift-JIS**, **EUC-KR**, **Windows-1252**, **UTF-16 LE/BE**, **UTF-32 LE/BE**), delimiter sniffing (`,`, `\t`, `;`, `|`), plus one-click **"Open As"** in the toolbar or status bar to override encoding, delimiter, or header mode on the fly.
  - **`.xlsx` / `.xls` / `.xlsb`**: Single-open streaming workbook reader (`ExcelDataReader` + `ExcelNumberFormat`) with instant 300-row first-paint, formatted numbers/percentages/dates, multi-core background loading of remaining sheets, and instant priority preemption when clicking any sheet tab.
  - **`.jsonl` / `.ndjson`**: Streaming `Utf8JsonReader` JSON Lines loader with automatic schema discovery across rows.
- **Zero-Copy View Operations & Productivity Tools**:
  - Multi-core **Sort** (numeric & case-insensitive text stable sort), **Filter** (`Ctrl+Shift+F`: Contains / Equals / linear-time `NonBacktracking` Regex), and $O(1)$ **Transpose**.
  - Multi-core background **Find** (`Ctrl+F`) with hit ordinal/total count (`3 / 120`) and CJK/ASCII row byte pre-filtering.
  - **Go To** (`Ctrl+G` anchored popover: `1200`, `C1200`, `1200:3`, `R1200C3`), **Cell Detail Panel** (`F2` with automatic JSON pretty-printing), live **Selection Statistics** (`Count / Sum / Avg / Min / Max`), **Follow Tail** mode for growing log CSVs, and **Copy As / Export** (`TSV`, `CSV`, `Markdown`, `JSON`, `SQL INSERT`).
  - **Hot-Switchable Light / Dark / System Theme** (with Windows 11 immersive dark titlebar) and **Hot-Switchable English / Simplified Chinese UI**, plus session & window placement persistence.

### Keyboard & Mouse Shortcuts

| Shortcut / Action | Description |
| :--- | :--- |
| `Ctrl + O` / `+` / Drag & Drop | Open one or more table files |
| `Ctrl + V` (outside text inputs) | Open file(s) directly from copied file or file path in clipboard |
| `Ctrl + F` / `F3` / `Shift + F3` | Open find bar / jump to next or previous match |
| `Ctrl + Shift + F` | Open row filter bar |
| `Ctrl + G` / `F2` | Open Go-To popover / Toggle Cell Detail panel |
| `Ctrl + C` / `Ctrl + Shift + C` | Copy selected cells as TSV / Copy with column headers |
| `Ctrl + Shift + S` | Export current view (visible columns, sort & filter) to UTF-8 CSV |
| `Ctrl + Tab` / `Ctrl + W` / Middle-Click | Switch tabs / Close active or clicked tab |
| `F5` / `Ctrl + R` / `F11` | Reload active file / Toggle Win32 full-screen mode |
| `Ctrl + Mouse Wheel` / Pinch Gesture | Zoom grid font size along even pixel steps (`10` – `28`) |
| `Shift + Mouse Wheel` / Touch Swipe | Scroll horizontally / Touch pan with inertia |

### Build, Test & Packaging

- **Requirements**: `.NET 10.0 SDK` on Windows; `Inno Setup 7` for building installers.
- **Build & Test**:
  ```powershell
  dotnet build SimpleExcelViewer.slnx -c Debug -warnaserror
  dotnet test SimpleExcelViewer.Tests/SimpleExcelViewer.Tests.csproj -c Debug
  dotnet run -c Release --project SimpleExcelViewer.Benchmarks
  ```
- **Batch Publish (`x64` & `ARM64`)**:
  Run `PublishAll.bat` to produce ReadyToRun `x64` and `ARM64` portable single-file executables and `bin\Release\` output, then compile `Installer\SimpleExcelViewer.iss` or `Installer\SimpleExcelViewer_SingleFile.iss` with Inno Setup 7 (`ISCC.exe`).

---

<a id="简体中文"></a>

## 简体中文

**SimpleExcelViewer** 是一款基于 **`.NET 10` (`WPF`)** 构建的极速、轻量级 Windows 只读表格查看器。项目的首要设计准则是：**不惜一切代价以最快速度把文件内容呈现在屏幕上**，即便是百兆乃至 GB 级大表也能瞬时首屏响应。

### 核心性能架构

1. **启动并发预读 + 首屏秒开抢跑 + 后台 SIMD 多核满血追平**
   - 命令行双击打开文件时，文件头部预读与 WPF/Autofac 容器初始化同步并行；首屏仅采样头部 `512 KB` 完成编码与分隔符嗅探并直接上屏（50 万行 CSV 首屏热态 **`~1 ms`**、冷态 **`~16 ms`**）。
   - 剩余全量数据在后台采用 32 MB 连续块 + `Parallel.For` 多核并行 + `.NET 10` 硬件向量化 `SearchValues<byte>` 高速追平（实测吞吐 **`1.4+ GB/s`**），支持随时点击 **`停止`（截断并直接浏览已载入数据）**。
   - 默认启用单实例命名管道秒切，从资源管理器打开第二个文件毫秒级直达现有窗口，免除进程冷启动开销。
2. **64 位扁平页式零碎片内存模型**
   - 每 `16,384` 行打包为连续的 `ulong[]` 页式偏移切片（配合页内稀疏溢出表无损兼容超宽不规则行），GC 堆几乎零小对象碎片，仅在可视区渲染单元格时按需解码文本。
3. **零堆分配自绘虚拟化网格（`FastWpfGrid`）**
   - 基于 `WriteableBitmap` 指针直写与 ClearType / 灰度字形缓存（`LockBits` + ASCII 一级无锁快取），单元格采用值类型 `readonly struct FastGridCell`，单帧单次 `BitmapContext` 直通，原生支持 Surface 多点触控惯性平移、双指捏合与 `Ctrl+滚轮` 偶数字号缩放。

### 主要特性

- **全格式与智能编码识别**：
  - **`.csv` / `.tsv` / `.txt`**：完整支持 RFC 4180 标准；多候选错误率打分精准区分 **UTF-8（含无 BOM）**、**GB18030 / GBK**、**Big5**、**Shift-JIS**、**EUC-KR**、**Windows-1252**、**UTF-16 LE/BE**、**UTF-32 LE/BE**，自动嗅探 `,`、`\t`、`;`、`|` 分隔符；支持随时通过工具栏或状态栏点击编码一键切换编码、分隔符或“首行作为表头”。
  - **`.xlsx` / `.xls` / `.xlsb`**：单次打开流式首屏 300 行秒开 + 其余工作表后台多核并行加载，点击未加载 Sheet 立即单开读取器抢占；内置 `ExcelNumberFormat` 还原百分比、千分位与日期格式并自动剔除末尾空样式行。
  - **`.jsonl` / `.ndjson`**：基于 `Utf8JsonReader` 流式解析 JSON Lines，跨行自动发现并扩展列。
- **零拷贝分析与桌面生产力体验**：
  - 多核后台 **稳定排序**（自动识别数值列与文本列，数值右对齐、文本左对齐）、**行筛选**（`Ctrl+Shift+F`：包含 / 等于 / `NonBacktracking` 线性时间安全正则）与 $O(1)$ **行列转置**。
  - 多核后台 **查找**（`Ctrl+F`）：支持中英文整行字节预筛与实时 `第 1 / 共 60 个` 计数。
  - **浮层跳转**（`Ctrl+G`：支持 `1200`、`C1200`、`1200:3`、`R1200C3`）、**单元格详情面板**（`F2`，自动美化格式化 JSON）、实时 **选区统计**（计数 / 求和 / 均值 / 最小 / 最大）、实时日志 **追踪追加（Tail）**、**复制为 `TSV / CSV / Markdown / JSON / SQL INSERT`** 及导出当前筛选排序视图。
  - **浅色 / 深色 / 跟随系统主题热切换**（同步 Windows 11 原生暗色标题栏与位图网格配色）、**中英双语即时热切换**，以及窗口位置与标签页会话自动恢复。

### 构建、测试与安装器打包

- **开发环境**：Windows + `.NET 10.0 SDK`，打包需 `Inno Setup 7`。
- **编译、测试与基准**：
  ```powershell
  dotnet build SimpleExcelViewer.slnx -c Debug -warnaserror
  dotnet test SimpleExcelViewer.Tests/SimpleExcelViewer.Tests.csproj -c Debug
  dotnet run -c Release --project SimpleExcelViewer.Benchmarks
  ```
- **一键发布（`x64` + `ARM64`）**：运行根目录 `PublishAll.bat` 生成开启 ReadyToRun 的 `x64` 与原生 `ARM64` 单文件便携版及框架依赖版至 `bin\`，随后使用 Inno Setup 7 编译 `Installer\SimpleExcelViewer.iss` 或 `Installer\SimpleExcelViewer_SingleFile.iss` 即可生成多语言安装包。

## License

[MIT License](LICENSE) © RainbowWolfer
