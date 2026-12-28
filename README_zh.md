<div align="center">

<img src="SimpleExcelViewer/Icon.png" alt="Simple Excel Viewer Logo" width="104" height="104" />

# Simple Excel Viewer

**专为极致文件打开速度打造的 Windows 轻量只读表格查看器，支持 CSV、Excel 与 JSONL。**

*基于 .NET 10 与 WPF 构建，结合多核 SIMD 并行索引与零分配位图光栅化渲染。*

[English](README.md) | 简体中文

[![CI](https://github.com/RainbowWolfer/SimpleExcelViewer/actions/workflows/ci.yml/badge.svg)](https://github.com/RainbowWolfer/SimpleExcelViewer/actions/workflows/ci.yml)
[![Latest Release](https://img.shields.io/github/v/release/RainbowWolfer/SimpleExcelViewer?include_prereleases&style=flat-square)](https://github.com/RainbowWolfer/SimpleExcelViewer/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/RainbowWolfer/SimpleExcelViewer/total?style=flat-square)](https://github.com/RainbowWolfer/SimpleExcelViewer/releases)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20(x64%20%7C%20ARM64)-0078D6?style=flat-square&logo=windows)](https://github.com/RainbowWolfer/SimpleExcelViewer/releases)
[![.NET](https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/github/license/RainbowWolfer/SimpleExcelViewer?style=flat-square)](LICENSE)

[官网](https://rainbowwolfer.github.io/SimpleExcelViewer/) · [下载](https://github.com/RainbowWolfer/SimpleExcelViewer/releases/latest) · [社区讨论](https://github.com/RainbowWolfer/SimpleExcelViewer/discussions) · [反馈 Bug](https://github.com/RainbowWolfer/SimpleExcelViewer/issues/new?template=bug_report.yml) · [功能建议](https://github.com/RainbowWolfer/SimpleExcelViewer/issues/new?template=feature_request.yml) · [更新日志](CHANGELOG.md)

</div>

---

## 界面预览

<p align="center">
  <img src="docs/images/overview-dark.png" alt="深色主题下多标签页打开 CSV、实时查找计数与正则高亮" width="900" />
  <br />
  <sub><b>多标签页、实时查找与正则染色</b>：同时打开 CSV、JSONL 与 Excel 文件，支持实时显示命中序号/总数以及按正则给单元格着色。</sub>
</p>

<p align="center">
  <img src="docs/images/json-detail.png" alt="流式 JSON Lines 视图与右侧 F2 单元格详情自动格式化嵌套 JSON" width="900" />
  <br />
  <sub><b>JSON Lines 与单元格详情（<code>F2</code>）</b>：流式解析 <code>.jsonl</code> 日志并自动发现字段，右侧详情栏自动缩进美化嵌套 JSON。</sub>
</p>

<p align="center">
  <img src="docs/images/excel-light.png" alt="浅色主题下的多工作表 Excel 工作簿与底部工作表标签切换" width="900" />
  <br />
  <sub><b>浅色主题与多工作表 Excel</b>：保留数值、千分位、百分比与日期显示格式，点击底部未加载的工作表标签立即优先抢占读取。</sub>
</p>

---

## 支持的文件格式

所有文件均以非独占只读共享模式（`FileShare.ReadWrite`）打开：不会锁死后台脚本或服务正在写入的日志与导出文件，也不会把前导零（`00123`）、长订单号或日期字符串擅自改坏。

| 类型 | 扩展名 | 说明 |
| --- | --- | --- |
| **分隔符文本** | `.csv` `.tsv` `.txt` | 完整支持 RFC 4180（引号内换行、转义双引号、超宽不规则行）。多候选错误率打分自动识别 UTF-8（含无 BOM）、GB18030/GBK、Big5、Shift-JIS、EUC-KR、Windows-1252、UTF-16 与 UTF-32，自动嗅探 `,` `Tab` `;` `\|` 分隔符，支持随时一键指定编码与分隔符重新解析 |
| **Excel 工作簿** | `.xlsx` `.xls` `.xlsb` | 单次打开流式首屏（前 300 行瞬时上屏），其余行与多个工作表后台并行加载；切换底部工作表时即时抢占优先级，并通过 `ExcelNumberFormat` 还原数值与日期格式 |
| **JSON Lines** | `.jsonl` `.ndjson` | 基于 `Utf8JsonReader` 流式读取，跨行动态发现并扩展新列，无需将整份文件反序列化为内存对象树 |

---

## 功能与性能架构

- **启动并发预读、首屏秒开与后台 SIMD 多核追平**
  - 双击或命令行打开文件时，头部 `512 KB` 样本预读与无容器零反射 WPF 启动同步并行（50 万行 CSV 首屏热态 **`~1 ms`**、冷态 **`~16 ms`**）。
  - 剩余全量数据在后台按 32 MB 连续块 + `Parallel.For` 多核并行 + `.NET 10` 硬件向量化 `SearchValues<byte>` 高速索引（吞吐 **`1.4+ GB/s`**），追平期间不阻塞滚动、选择与查找，也可随时点击 **停止** 直接浏览已载入部分。
  - 默认启用单实例命名管道转交：从资源管理器打开第二个文件毫秒级直达现有窗口，省去进程冷启动开销。
- **零拷贝内存映射与零分配位图网格**
  - 大文件采用非独占只读 `MemoryMappedFile` 多窗口寻址（突破 `2 GiB` 单文件边界），CSV 偏移量按每 `16,384` 行打包为连续 `ulong[]` 页（配合页内稀疏溢出表兼容超宽不规则行），消除 GC 小对象碎片，仅对当前可视区单元格按需解码文本。
  - `FastWpfGrid` 直接向 `WriteableBitmap` 光栅化绘制，带 ClearType / 灰度字形缓存与值类型 `readonly struct FastGridCell`，滚动渲染帧零堆分配。
- **查找、行筛选、排序与转置**
  - 后台多核 **查找**（`Ctrl+F`）：支持中英文整行字节预筛与实时 `1 / 1,000` 命中计数。
  - **行筛选**（`Ctrl+Shift+F`）：支持子串包含、精确相等，以及防灾难性回溯的 `NonBacktracking` 线性时间正则表达式。
  - 自动区分数值列与文本列的 **稳定排序**、支持多选批量显隐/重排/左中右对齐的列管理对话框、正则单元格高亮规则，以及零数据拷贝的 $O(1)$ **行列转置**。
- **数据检视、日志追尾与导出**
  - **快速跳转**（`Ctrl+G`）：支持纯行号（`1200`）、Excel 坐标（`C1200`）与行列号（`1200:3`、`R1200C3`）。
  - **单元格详情面板**（`F2`）：查看完整多行内容，遇到 JSON 对象或数组自动美化缩进。
  - 框选任意数值单元格，状态栏实时显示 **计数、求和、均值、最小值与最大值**。
  - **追踪追加（Follow Tail）**：监控持续写入的 CSV 日志并增量追加新行，无需整表重读。
  - **复制为**（`TSV`、`CSV`、`Markdown`、`JSON`、`SQL INSERT`，可选带表头）与 **导出当前视图**（`Ctrl+Shift+S`，按当前可见列、排序与筛选结果保存为 UTF-8 CSV）。
- **桌面细节与触屏体验**
  - **浅色 / 深色 / 跟随系统** 主题热切换（同步 Windows 11 暗色标题栏与表格配色）及 **简体中文 / English** 即时热切换。
  - 自动记忆窗口位置、未关闭的标签页与最近打开记录；在非输入框焦点下按 `Ctrl+V` 可直接打开剪贴板里复制的文件或文件路径。
  - 针对 Surface Pro 等触屏设备支持原生多点触控惯性平移、双指捏合偶数字号缩放（`10`–`28`）与防误触标签页拖拽阈值。

---

## 常用快捷键与手势

| 操作 | 快捷键 / 触控手势 |
| --- | --- |
| 打开文件 · 从剪贴板路径直接打开 | `Ctrl+O`（或拖拽文件到窗口） · `Ctrl+V`（非输入框焦点） |
| 查找 · 下一个 / 上一个匹配 | `Ctrl+F` · `F3` / `Shift+F3` |
| 行筛选栏 · 跳转到行或单元格 | `Ctrl+Shift+F` · `Ctrl+G` |
| 开关单元格详情侧栏 | `F2` |
| 复制选区（TSV） · 连同列标题一起复制 | `Ctrl+C` · `Ctrl+Shift+C` |
| 将当前筛选与排序视图导出为 CSV | `Ctrl+Shift+S` |
| 切换标签页 · 关闭标签页 | `Ctrl+Tab` · `Ctrl+W`（或鼠标中键点标签） |
| 重新加载当前文件 · 全屏切换 | `F5`（`Ctrl+R`） · `F11` |
| 缩放表格字号（`10`–`28` 偶数字号阶梯） | `Ctrl + 鼠标滚轮` / 触屏双指捏合 |
| 横向滚动 · 平移画布 | `Shift + 鼠标滚轮` / 触屏单指惯性滑动 |

---

## 下载

### 系统要求
- Windows 10（19041 及以上）或 Windows 11，原生支持 **x64** 与 **ARM64**。

### 该下哪个文件？
每个 [Release](https://github.com/RainbowWolfer/SimpleExcelViewer/releases/latest) 提供 4 个包，按下面两步选择即可：

1. **x64 还是 ARM64？** 绝大多数电脑选 `Win64`（x64）；高通骁龙笔记本或二合一平板（如 Surface Pro 11）选 `ARM64`。
2. **安装版还是单文件便携版？**
   - **安装版（Installer，约 3.9 MB）** 是体积小巧的框架依赖安装包：如果电脑还没装 [.NET 10 桌面运行时](https://dotnet.microsoft.com/download/dotnet/10.0)，安装向导会自动下载并装好；默认安装到 `C:\Program Files\RainbowWolfer\Simple Excel Viewer\`，创建开始菜单快捷方式，并在资源管理器右键菜单加上 **“使用 SimpleExcelViewer 打开”**。
   - **便携版（Portable）** 是内置完整 .NET 10 运行时的自包含单文件 `.exe`：不需要安装，也不需要管理员权限，放到任意文件夹或 U 盘双击就能用。

| 文件 | 说明 |
| --- | --- |
| `SimpleExcelViewer_V*_Win64_Installer.exe` | x64 安装版，框架依赖（**绝大多数电脑推荐下载这个**） |
| `SimpleExcelViewer_V*_Win64_Portable.exe` | x64 单文件便携版 `.exe`，自包含免安装 |
| `SimpleExcelViewer_V*_ARM64_Installer.exe` | ARM64 安装版，框架依赖（**骁龙本 / Surface Pro 推荐**） |
| `SimpleExcelViewer_V*_ARM64_Portable.exe` | ARM64 单文件便携版 `.exe`，自包含免安装 |

> [!NOTE]
> **关于 Windows SmartScreen 提示**：本项目没有购买商业代码签名证书，第一次运行时 Windows 可能会弹出 *“Windows 已保护你的电脑”*，点击 **“更多信息 → 仍要运行”** 即可。所有发行包均由 GitHub Actions 从公开源码自动编译生成，可以用 `SHA256SUMS.txt` 校验文件哈希。

---

## 关于这个项目

- **为什么做这个工具**：日常排查问题经常要看几百 MB 的 CSV 导出表、`.jsonl` 日志和多工作表 `.xlsx`，用传统电子表格软件不仅启动慢、有 104 万行上限、会锁死磁盘文件，还经常把前导零或长数字自动改掉，所以做了一个只管“秒开和查看”的轻量工具。
- **个人项目**：按我自己日常在台式机和 Surface Pro 上的使用习惯打磨并开源出来，功能取舍以启动速度、渲染流畅度和实际顺手程度为准。
- **开发方式**：项目早期手写完成，近期基于 `.NET 10` 重构演进时也配合了 AI 编程助手；架构取舍、性能红线与交互细节由我把控，代码通过严格的 `.editorconfig` 风格约束、零警告编译门禁和单元测试回归。*（软件本身是 100% 纯本地离线查看器，零遥测、无任何联网请求。）*

---

## 从源码构建

### 环境要求
- Windows 10（19041+）或 Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- 可选：Visual Studio 2026 或 JetBrains Rider
- 可选（编译安装包）：[Inno Setup 7](https://jrsoftware.org/isinfo.php)

### 编译、测试与基准

```powershell
git clone https://github.com/RainbowWolfer/SimpleExcelViewer.git
cd SimpleExcelViewer

# nuget.config 已配置 ./Nugets 本地包源，会自动还原内部包
dotnet restore SimpleExcelViewer.slnx
dotnet build SimpleExcelViewer.slnx -c Release -warnaserror

dotnet test SimpleExcelViewer.slnx -c Release
dotnet run -c Release --project SimpleExcelViewer.Benchmarks
```

### 打包脚本

- `Scripts\Build Release Matrix.bat`：一次生成全部 4 个发行包（`Win64` / `ARM64` × `Installer` / `Portable`），自动校验 PE 架构头与零调试探针残留，并输出 `SHA256SUMS.txt` 与 `bin\Publish\RELEASE_NOTES.md`（GitHub Actions 发版直接调用此脚本）。
- `PublishAll.bat`：本地一键打包入口（若本机未安装 Inno Setup 7，会自动回退为仅构建双架构单文件便携版）。
- `Installer\Build Installer.bat`：用 Inno Setup 7 将已发布目录编译为多语言安装包，支持 `--arch x64|arm64`、`--version`、`--input-dir`、`--no-pause`。

---

## 参与贡献与安全反馈

欢迎提交 Bug 报告、特殊编码样本、性能优化和翻译改进。提交前请先阅读 [CONTRIBUTING.md](CONTRIBUTING.md)、[行为准则](CODE_OF_CONDUCT.md) 和 [SECURITY.md](SECURITY.md)。

---

## 开源协议

[MIT License](LICENSE)
