<div align="center">

<img src="SimpleExcelViewer/Icon.png" alt="Simple Excel Viewer Logo" width="104" height="104" />

# Simple Excel Viewer

**A read-only CSV, Excel and JSONL viewer for Windows, built for maximum file-opening speed.**

*Built from scratch with .NET 10, WPF, multi-core SIMD indexing and a zero-allocation bitmap grid.*

English | [简体中文](README_zh.md)

[![CI](https://github.com/RainbowWolfer/SimpleExcelViewer/actions/workflows/ci.yml/badge.svg)](https://github.com/RainbowWolfer/SimpleExcelViewer/actions/workflows/ci.yml)
[![Latest Release](https://img.shields.io/github/v/release/RainbowWolfer/SimpleExcelViewer?include_prereleases&style=flat-square)](https://github.com/RainbowWolfer/SimpleExcelViewer/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/RainbowWolfer/SimpleExcelViewer/total?style=flat-square)](https://github.com/RainbowWolfer/SimpleExcelViewer/releases)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20(x64%20%7C%20ARM64)-0078D6?style=flat-square&logo=windows)](https://github.com/RainbowWolfer/SimpleExcelViewer/releases)
[![.NET](https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/github/license/RainbowWolfer/SimpleExcelViewer?style=flat-square)](LICENSE)

[Website](https://rainbowwolfer.github.io/SimpleExcelViewer/) · [Download](https://github.com/RainbowWolfer/SimpleExcelViewer/releases/latest) · [Discussions](https://github.com/RainbowWolfer/SimpleExcelViewer/discussions) · [Report a Bug](https://github.com/RainbowWolfer/SimpleExcelViewer/issues/new?template=bug_report.yml) · [Request a Feature](https://github.com/RainbowWolfer/SimpleExcelViewer/issues/new?template=feature_request.yml) · [Changelog](CHANGELOG.md)

</div>

---

## Preview

<p align="center">
  <img src="docs/images/overview-dark.png" alt="Dark theme with multiple open tabs, instant search count and regex highlights" width="900" />
  <br />
  <sub><b>Tabs, instant search and highlights</b>: keep CSV, JSONL and Excel files open together, search with live match counts and color rows or cells with regex rules.</sub>
</p>

<p align="center">
  <img src="docs/images/json-detail.png" alt="Streaming JSON Lines view with pretty-printed JSON in the Cell Detail side panel" width="900" />
  <br />
  <sub><b>JSON Lines and Cell Detail (<code>F2</code>)</b>: stream <code>.jsonl</code> logs into columns automatically and inspect nested JSON payloads in the side panel.</sub>
</p>

<p align="center">
  <img src="docs/images/excel-light.png" alt="Light theme showing a multi-sheet Excel workbook with formatted numbers and bottom worksheet tabs" width="900" />
  <br />
  <sub><b>Light theme and multi-sheet Excel</b>: numbers, percentages and dates keep their display format, and clicking any unloaded worksheet tab jumps it to the front of the queue.</sub>
</p>

---

## Supported Formats

Every file is opened strictly read-only with shared read/write access (`FileShare.ReadWrite`). It never locks a log or export file that another script or server is still writing, and it never mutates leading zeros (`00123`), long IDs or dates.

| Format | Extensions | Notes |
| --- | --- | --- |
| **Delimited Text** | `.csv` `.tsv` `.txt` | Full RFC 4180 support (quoted newlines, escaped quotes, ragged wide rows). Automatic multi-candidate encoding detection across UTF-8 (with or without BOM), GB18030/GBK, Big5, Shift-JIS, EUC-KR, Windows-1252, UTF-16 and UTF-32, plus delimiter sniffing (`,` `Tab` `;` `\|`) and one-click override |
| **Excel Workbooks** | `.xlsx` `.xls` `.xlsb` | Single-open streaming first-paint (first 300 rows appear immediately), parallel background loading of remaining rows and sheets, instant priority preemption when switching worksheet tabs, and `ExcelNumberFormat` formatting |
| **JSON Lines** | `.jsonl` `.ndjson` | Streaming `Utf8JsonReader` parser that discovers new columns across rows without deserializing the entire file into a DOM tree |

---

## Features

- **Instant first-paint and background indexing**
  - When launched with a file path, the header sample (`512 KB`) is prefetched in parallel with zero-reflection WPF startup (`~1 ms` warm / `~16 ms` cold first-paint on a 500k-row CSV).
  - Remaining bytes are indexed in the background across all CPU cores using `Parallel.For` and `.NET 10` SIMD `SearchValues<byte>` (`1.4+ GB/s`). You can scroll, select and search immediately, or click **Stop** at any point to browse what is already loaded.
  - Double-clicking another file in File Explorer hands the path over a named pipe to the existing window in milliseconds instead of starting a second process.
- **Zero-copy memory mapping and zero-allocation bitmap grid**
  - Large CSV and JSONL files are backed by non-exclusive read-only memory-mapped windows (`> 2 GiB`) and indexed by flat 16,384-row `ulong[]` pages (with a sparse overflow table for extra-wide rows), decoding strings only for the cells currently on screen.
  - `FastWpfGrid` draws directly to a `WriteableBitmap` with ClearType / grayscale glyph caching and value-type `readonly struct FastGridCell`, producing zero per-frame heap allocations while scrolling.
- **Find, filter, sort and transpose**
  - Multi-core background **Find** (`Ctrl+F`) with CJK/ASCII byte pre-filtering and live `3 / 1,000` match counters.
  - **Row Filter** (`Ctrl+Shift+F`) supporting substring match, exact match and linear-time `NonBacktracking` regular expressions.
  - Numeric-aware stable **Column Sort**, multi-select column visibility/reorder/alignment dialog, regex highlight rules, and zero-copy $O(1)$ **Transpose**.
- **Inspection, tailing and export**
  - **Go To** popover (`Ctrl+G`) accepts row numbers (`1200`), Excel addresses (`C1200`) and row/column pairs (`1200:3` or `R1200C3`).
  - **Cell Detail** panel (`F2`) shows full multi-line cell text and automatically pretty-prints JSON objects and arrays.
  - Drag across numeric cells to see live **Count, Sum, Avg, Min and Max** in the status bar.
  - **Follow Tail** mode watches growing log CSVs and appends new rows without reloading from scratch.
  - **Copy As** (`TSV`, `CSV`, `Markdown`, `JSON`, `SQL INSERT`, with or without headers) and **Export Current View** (`Ctrl+Shift+S`) to save the active filtered, sorted and reordered view as UTF-8 CSV.
- **Desktop details and touch**
  - Hot-switchable **Dark, Light and System** themes (including Windows 11 dark titlebar) and instant **English / 简体中文** UI switching.
  - Remembers window placement, open tabs and recent files across sessions; `Ctrl+V` outside text boxes opens copied files or file paths directly from the clipboard.
  - Native Windows multi-touch pan with inertia, pinch-to-zoom along even pixel font sizes (`10`–`28`) and touch-safe tab drag thresholds for tablets like Surface Pro.

---

## Keyboard & Touch Reference

| Action | Shortcut / Gesture |
| --- | --- |
| Open file(s) · Open from clipboard path | `Ctrl+O` (or drag & drop) · `Ctrl+V` (outside text inputs) |
| Find · Next / Previous match | `Ctrl+F` · `F3` / `Shift+F3` |
| Row filter bar · Go To row or cell | `Ctrl+Shift+F` · `Ctrl+G` |
| Toggle Cell Detail panel | `F2` |
| Copy selection (TSV) · Copy with headers | `Ctrl+C` · `Ctrl+Shift+C` |
| Export current filtered & sorted view to CSV | `Ctrl+Shift+S` |
| Switch tabs · Close tab | `Ctrl+Tab` · `Ctrl+W` (or middle-click tab) |
| Reload active file · Fullscreen | `F5` (`Ctrl+R`) · `F11` |
| Zoom grid font size (`10`–`28`) | `Ctrl + Mouse Wheel` / Two-finger pinch |
| Horizontal scroll · Pan grid | `Shift + Mouse Wheel` / Touch swipe with inertia |

---

## Download

### Requirements
- Windows 10 (version 19041 or later) or Windows 11, on **x64** or **ARM64**.

### Which file?
Every [release](https://github.com/RainbowWolfer/SimpleExcelViewer/releases/latest) includes 4 executables:

1. **x64 or ARM64?** Most PCs are x64 (`Win64`). Pick `ARM64` for Snapdragon laptops and tablets such as Surface Pro 11.
2. **Installer or Portable?**
   - **Installer** (`~3.9 MB`) is a compact framework-dependent setup. If the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) is missing, the installer downloads and installs it automatically, puts the app in `C:\Program Files\RainbowWolfer\Simple Excel Viewer\`, adds Start menu shortcuts, and registers **"Open With SimpleExcelViewer"** in the File Explorer right-click menu.
   - **Portable** is a self-contained single-file `.exe` with the .NET 10 runtime bundled inside. It needs no installation and no admin rights; drop it in any folder or on a USB drive and run it.

| File | Package |
| --- | --- |
| `SimpleExcelViewer_V*_Win64_Installer.exe` | x64 installer, framework-dependent (**recommended for most PCs**) |
| `SimpleExcelViewer_V*_Win64_Portable.exe` | x64 single-file portable `.exe`, self-contained |
| `SimpleExcelViewer_V*_ARM64_Installer.exe` | ARM64 installer, framework-dependent (**recommended for Snapdragon / Surface Pro**) |
| `SimpleExcelViewer_V*_ARM64_Portable.exe` | ARM64 single-file portable `.exe`, self-contained |

> [!NOTE]
> **Windows SmartScreen**: Simple Excel Viewer is not signed with a paid commercial code-signing certificate, so Windows may show *"Windows protected your PC"* the first time you launch it. Click **More info → Run anyway**. Every release binary is built directly by GitHub Actions from the public source code, and `SHA256SUMS.txt` lets you verify the file hash.

---

## About This Project

- **Why build it**: I often need to inspect multi-hundred-MB CSV exports, `.jsonl` event logs and multi-sheet `.xlsx` dumps without waiting for Excel to start, hitting the 1,048,576-row cap, locking files on disk or having leading zeros silently stripped.
- **A personal project**: It is built around my own daily workflow on Windows desktops and a Surface Pro, and shared openly for anyone who needs the same kind of fast read-only viewer.
- **How it is developed**: The project originally started by hand and was modernized on `.NET 10` with the help of AI coding assistants, while I direct the architecture, performance budgets and UI details under strict style rules, a zero-warning compiler gate and automated unit tests. *(The app itself is a 100% offline local table viewer with zero telemetry and zero network requests.)*

---

## Building from Source

### Prerequisites
- Windows 10 (19041+) or Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Optional: Visual Studio 2026 or JetBrains Rider
- Optional, for installers: [Inno Setup 7](https://jrsoftware.org/isinfo.php)

### Build, Test & Benchmark

```powershell
git clone https://github.com/RainbowWolfer/SimpleExcelViewer.git
cd SimpleExcelViewer

# Local NuGet packages in ./Nugets are picked up automatically via nuget.config
dotnet restore SimpleExcelViewer.slnx
dotnet build SimpleExcelViewer.slnx -c Release -warnaserror

dotnet test SimpleExcelViewer.slnx -c Release
dotnet run -c Release --project SimpleExcelViewer.Benchmarks
```

### Packaging Scripts

- `Scripts\Build Release Matrix.bat`: builds all 4 release packages (`Win64` / `ARM64` × `Installer` / `Portable`), verifies PE headers and zero Debug probe residue, and generates `SHA256SUMS.txt` plus `bin\Publish\RELEASE_NOTES.md` (the exact script GitHub Actions runs).
- `PublishAll.bat`: convenience wrapper around the release matrix build (falls back to portable single-file builds if Inno Setup 7 is not installed locally).
- `Installer\Build Installer.bat`: compiles the Inno Setup 7 installer from a published directory. Options: `--arch x64|arm64`, `--version`, `--input-dir`, `--no-pause`.

---

## Contributing & Security

Bug reports, encoding edge cases, performance improvements and translations are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md), the [Code of Conduct](CODE_OF_CONDUCT.md) and [SECURITY.md](SECURITY.md) first.

---

## License

[MIT License](LICENSE)
