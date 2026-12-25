---
name: extend-table-engine
description: >-
  扩展或优化 SimpleExcelViewer 的表格解析引擎（ITableBook / ITableData / TableBookLoader）
  与 FastWpfGrid 只读位图光栅化渲染器时的架构指南与零分配性能红线。
  当新增表格格式（如 Parquet、JSONL、SQLite）、新增排序/过滤视图、或修改 FastWpfGrid 绘制与滚动逻辑时加载。
---

# 表格解析引擎与 FastWpfGrid 极速渲染架构指南

`SimpleExcelViewer` 的核心竞争力是**不惜一切代价以最快速度展示文件首屏**，并在百万行规模下保持极低 GC 停顿与高帧率滚动。修改数据层或网格层前，必须遵守以下设计契约。

---

## 一、 接入新文件格式（`ITableBook` & `ITableData`）

相关源码：
- `SimpleExcelViewer/Interfaces/ITableData.cs`
- `SimpleExcelViewer/Models/TableBookLoader.cs`
- `SimpleExcelViewer/AppConfig.cs`

### 1. 首屏秒开协议（Instant First-Paint Protocol）
任何格式加载器接入 `TableBookLoader.OpenInstantAsync` 时，**禁止**等全文件解析完才返回 `ITableBook`：
1. **首屏抢跑（目标 `< 30 ms`）**：只读取文件头部采样块或前 `300` 行数据，立即填充 `ColumnNames` 与首屏行页，构造 `LoadedTableBook` 返回给 UI 线程渲染上屏。
2. **后台流式/多核追平**：若文件仍有剩余数据，设置 `hasBackgroundWork: true`，在后台线程继续解析并分批发布新页。
3. **进度与行数通知节流（硬规则）**：
   - 后台触发 `RowsChanged` 与 `book.UpdateBackgroundStatus(...)` 的最小间隔不得低于 **`60 ms`**（禁止逐行通知 UI）。
   - `FastGridControl.NotifyRefresh` 已对「列数不变、行数单调增长且 `RecountColumnWidths == false`」做过 `isProgressiveRowAppend` 无打断优化，后台追加行时 `TableModel.RefreshDimensions()` 必须传 `recountColumnWidths: false`，以保留用户当前滚动位置与选区。
4. **支持中途截断（`Interrupt & Show`）**：后台循环必须响应 `book.Token.IsCancellationRequested`，被中断时保留已发布的全部行页并调用 `MarkCompleted(false)`。

### 2. 内存布局规范（拒绝百万小对象碎片）
- **禁止**为每一行分配独立的 `string[]`、`object[]` 或 `CellSlice[]` 存入百万行 `List`（100 万行会产生数百万个 GC 引用对象头）。
- **推荐页式扁平数组（Paged Flat Arrays）与只读虚拟内存映射（Zero-Copy MMF）**：
  - 文本字节流格式（如 CSV / TSV）：参考 `FastDelimitedTableData` + `MemoryMappedByteSource`，大文件（默认 `>= 16 MB` 且非 UTF-16/UTF-32 转码）直接以 `FileShare.ReadWrite | FileShare.Delete` 建立 64 位只读 `MemoryMappedFile`，按 64 MB 零拷贝窗口登记 `ByteChunk`（天然突破单数组 2 GiB 下标限制且零托管 LOH `byte[]` 拷贝），小文件与 `FollowTail` 增量尾部走托管 `byte[]` 块；每 `16,384` 行组成一个 `RowPage`，用单个连续 `ulong[PageSize * ColumnCount]` 打包 `(Start, Length, Flags)`，仅在 `GetCellText(row, col)` 被可视区调用时按需解码。访问非托管映射切片必须走 `MemoryMappedByteSource.TryAcquireSlice` / `ReleaseSlice` 分片引用计数作用域，严禁将映射 `ReadOnlySpan<byte>` 泄露到作用域之外。
  - 结构化反序列化格式（如 Excel / JSONL / Parquet / SQLite）：参考 `StringPageTableData` 与 `JsonLinesBookLoader`，按 `4,096` 行一页存入页式行表，并对高频短 ASCII 字符串与小整数做池化去重。
- **接入步骤清单**：
  1. 实现 `ITableData`（包含 `GetCellText` 与极速 `TryFindNext` 搜索预筛）。
  2. 在 `TableBookLoader.OpenInstantAsync` 按扩展名分发。
  3. 在 `AppConfig.ValidExtensionsSet`、`ValidExtensionsWithoutDot`、`ValidFileFilterString` 及 `Installer/Common.iss` 右键菜单注册中同步新增扩展名。

---

## 二、 扩展排序、筛选或逻辑视图（`TableModel`）

相关源码：`SimpleExcelViewer/Models/TableModel.cs`

- **零数据拷贝映射**：`ITableData` 始终保持只读原始顺序；一切列隐藏、列重排、行列转置（`IsTransposed`）、以及未来的行排序/行过滤，均在 `TableModel` 中通过索引映射表（如 `_visibleColumnMap`、虚拟 `_visibleRowMap`）完成坐标换算。
- **坐标双向换算一致性**：修改映射逻辑后，必须同步核对以下 4 处映射一致：
  1. `GetCell` / `GetCellText` / `GetColumnHeaderText` / `GetRowHeaderText`
  2. `TryMapDataToModelAddress` 与 `MapModelToDataAddress`（用于 `Ctrl+F` 搜索定位跳转）
  3. 表头右键菜单中的 `Copy selected column name(s)` 与冻结列索引
  4. `OnColumnReorder` 拖拽重排列

---

## 三、 修改 `FastWpfGrid` 渲染引擎红线

相关源码：`FastWpfGrid/`

1. **保持纯只读轻量定位**：不要加回内联 `TextBox` 编辑器、单元格图片加载器或单元格内伪按钮 `ActiveRegion`。
2. **值类型零分配**：`IFastGridModel.GetCell` / `GetRowHeader` / `GetColumnHeader` 返回 `readonly struct FastGridCell`；新增视觉属性（如徽章色、底边线）直接在 `FastGridCell` struct 上扩展紧凑字段，禁止引入堆分配引用包装。
3. **单次锁位图上下文**：所有像素级绘制扩展必须接收外层 `RenderGrid()` 锁定的 `BitmapContext`（如 `FillRectangleContext`、`DrawRectangleContext`、`DrawStringContext`），连续水平像素优先使用 `new Span<int>(ptr, len).Fill(color)` 触发 JIT SIMD 向量化填充。
4. **高 DPI 换算一致性**：对外暴露的列宽、`RowHeaderWidth`、`ColumnHeaderHeight`、`FastGridLayout` 一律存储 **96 DPI 逻辑像素**，内部位图绘制时统一通过 `DpiDetector` 换算设备像素，切勿把乘过 DPI 的设备像素写回 `Layout` 导致二次放大。
