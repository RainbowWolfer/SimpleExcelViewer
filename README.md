# SimpleExcelViewer

[English](#english) | [简体中文](#简体中文)

---

<a id="english"></a>

## English

**SimpleExcelViewer** is an ultra-fast, lightweight, read-only table viewer for Windows built with **`.NET 10` (`WPF`)**. It is engineered with one uncompromising goal: **render the first screen of any table file as fast as humanly possible**, even for multi-hundred-MB or GB-scale datasets.

### Why It's Fast

- **Instant First-Paint + Multi-Core SIMD Indexing**:
  - Reads a `512 KB` header sample via `RandomAccess.Read`, sniffs encoding & delimiter, and renders headers plus the first screen onto the window in **tens of milliseconds**.
  - Indexes the remaining file seamlessly in the background across all CPU cores (`Parallel.For` + hardware-accelerated `SearchValues<byte>`) without blocking scrolling, selection, or search—and supports one-click **`Stop` (Interrupt & Show)** at any moment.
- **Zero-Fragmentation 64-Bit Paged Memory Layout**:
  - Instead of allocating millions of `string` or `CellSlice[]` objects on the GC heap, raw file bytes are kept in 32 MB line-aligned chunks and indexed via flat 16,384-row pages (`ulong[PageSize * ColumnCount]`), decoding strings on demand only for visible viewport cells.
- **Zero-Allocation Bitmap Grid (`FastWpfGrid`)**:
  - Custom `WriteableBitmap` rasterizer with ClearType / grayscale glyph caching (`LockBits` + lock-free ASCII fast path), `Span<int>.Fill` SIMD scanline fills, single-lock `BitmapContext` pass-through, and value-type `readonly struct FastGridCell` (zero heap allocations per rendered frame).

### Key Features

- **Broad Format & Automatic Encoding Support**:
  - **`.csv` / `.tsv` / `.txt`**: Full RFC 4180 compliance (quoted fields containing delimiters, multiline cells, `""` escaped quotes), automatic encoding detection (**UTF-8 with/without BOM**, **GB18030 / GBK**, **UTF-16 LE/BE**, **UTF-32**), and automatic delimiter sniffing (`,`, `\t`, `;`, `|`).
  - **`.xlsx` / `.xls` / `.xlsb`**: Streaming workbook reader powered by `ExcelDataReader` with instant 300-row first-paint, bottom multi-sheet tab bar, and on-demand priority sheet switching.
- **Zero-Copy View Transformations**:
  - $O(1)$ **Transpose** (swap rows and columns instantly).
  - Drag-and-drop column reordering directly on headers or via the **Columns** manager dialog (show/hide/invert/reset).
  - One-click **Freeze Columns / Rows** from header context menus & double-click header dividers to auto-fit width.
  - Multiple column header numbering modes (`Name`, `0-based Index`, `1-based Number`, `Excel Alphabet A/B/C`).
- **Instant Search & Conditional Highlighting**:
  - Built-in `Ctrl+F` search bar with row-level byte pre-filtering, viewport match highlighting, and active match cell framing.
  - Pre-compiled regular expression (`RegexOptions.Compiled`) conditional text/background highlighting rules.

### Keyboard & Mouse Shortcuts

| Shortcut / Action | Description |
| :--- | :--- |
| `Ctrl + O` / Drag & Drop | Open one or more table files |
| `Ctrl + V` (outside text inputs) | Open file(s) directly from copied file or file path in clipboard |
| `Ctrl + F` / `F3` / `Shift + F3` | Open find bar / jump to next or previous match |
| `Ctrl + C` / `Ctrl + Shift + C` | Copy selected cells as TSV / Copy with column headers |
| `Ctrl + A` / `Esc` | Select all cells / Clear current selection or close search bar |
| `F5` / `Ctrl + R` | Reload active file |
| `Ctrl + W` / Middle-Click Tab | Close active or clicked tab |
| `F11` | Toggle full-screen mode |
| `Ctrl / Shift + Mouse Wheel` | Scroll horizontally |
| Double-Click Header Divider | Auto-fit column width or row header width to content |

### Build & Packaging

- **Requirements**: `.NET 10.0 SDK` (or newer) on Windows; `Inno Setup 7` for building installers.
- **Development Build**:
  ```powershell
  dotnet build SimpleExcelViewer.slnx -c Debug
  ```
- **Batch Publish (Portable Single-File & Framework-Dependent)**:
  Run `PublishAll.bat` to produce `x64` / `x86` portable single-file executables and `bin\Release\` output, then compile `Installer\SimpleExcelViewer.iss` or `Installer\SimpleExcelViewer_SingleFile.iss` with Inno Setup 7 (`ISCC.exe`).

---

<a id="简体中文"></a>

## 简体中文

**SimpleExcelViewer** 是一款基于 **`.NET 10` (`WPF`)** 构建的极速、轻量级 Windows 只读表格查看器。项目的首要设计准则是：**不惜一切代价以最快速度把文件内容呈现在屏幕上**，即便是百兆乃至 GB 级大表也能瞬时首屏响应。

### 核心性能架构

1. **首屏秒开抢跑 + 后台 SIMD 多核满血追平**
   - 打开文件时仅通过 `RandomAccess.Read` 预读头部 `512 KB` 采样块，毫秒级完成编码与分隔符嗅探并将表头与首屏数据直接渲染上屏。
   - 剩余全量数据在后台利用 32 MB 行对齐连续内存池 + `Parallel.For` 多核并行 + `.NET 10` 硬件向量化 `SearchValues<byte>` 高速追平（无感增量更新总行数，不重置用户当前滚动位置与选区），并支持随时点击 **`Stop`（截断并直接浏览已载入数据）**。
2. **64 位扁平页式零碎片内存模型**
   - 彻底摒弃按行/按格分配百万个 `string` 或 `CellSlice[]` 数组的传统做法：每 `16,384` 行打包为连续的 `ulong[]` 页式偏移切片（32 位块内偏移 + 31 位字节长度 + 1 位双引号反转义标志），GC 堆几乎零碎片，仅在可视区渲染单元格时按需解码文本。
3. **零堆分配自绘虚拟化网格（`FastWpfGrid`）**
   - 基于 `WriteableBitmap` 指针直写与 ClearType / 灰度字形缓存（`LockBits` 光栅化 + ASCII 一级无锁缓存），单元格采用值类型 `readonly struct FastGridCell`，单帧渲染全程单次 `BitmapContext` 透传 + `Span<int>.Fill` SIMD 扫描线填充 + `ReadOnlySpan<char>` 零分配多行绘制，滚动丝滑不掉帧。

### 主要特性

- **全格式与自动编码支持**：
  - **`.csv` / `.tsv` / `.txt`**：完整支持 RFC 4180 标准（双引号包裹千分位/分隔符、跨行单元格、`""` 转义双引号）；自动识别 **UTF-8（含无 BOM）**、**GB18030 / GBK**（国内 Excel 导出零乱码）、**UTF-16 LE/BE** 等编码，自动嗅探 `,`、`\t`、`;`、`|` 分隔符。
  - **`.xlsx` / `.xls` / `.xlsb`**：基于 `ExcelDataReader` 流式读取，首屏 300 行秒开，底部配备多 Sheet 工作表切换栏，点击未加载 Sheet 自动抢占优先读取。
- **零数据拷贝视图变换**：
  - 一键 $O(1)$ **行列转置（Transpose）**。
  - 支持表头直接按住拖拽重排列，或通过 **Columns** 弹窗批量显隐、反选与拖拽排序。
  - 表头/行头右键支持 **一键冻结行列（Freeze）** 与隐藏列，双击列分隔线按内容（含末行长 ID 采样）自适应列宽；支持 4 种列头标号模式（纯列名 / 0 起始索引 / 1 起始序号 / Excel 字母列号）。
- **极速搜索与正则条件染色**：
  - `Ctrl+F` 内联搜索栏（ASCII 关键字支持整行原始字节级快速预筛，99% 未命中行零字符串解码直接跳过），支持视口全局浅黄高亮与当前焦点橙框锁定。
  - 支持自定义多优先级预编译正则（`RegexOptions.Compiled`）背景色/前景色高亮规则。

### 构建与安装器打包

- **开发环境**：Windows + `.NET 10.0 SDK`（或更高版本），打包需 `Inno Setup 7`。
- **日常编译**：`dotnet build SimpleExcelViewer.slnx -c Debug`
- **一键发布与制作安装包**：运行根目录 `PublishAll.bat` 生成独立单文件便携版（Portable）与框架依赖版至 `bin\`，随后使用 Inno Setup 7 编译 `Installer\SimpleExcelViewer.iss` 即可生成多语言安装包。

## License

[MIT License](LICENSE) © RainbowWolfer
