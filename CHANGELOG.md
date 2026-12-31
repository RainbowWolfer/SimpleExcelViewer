# Changelog

All notable changes to **Simple Excel Viewer** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.3.0] - 2026-12-31

### Added
- **Zero-copy `MemoryMappedFile` engine (`> 2 GiB`)**: Non-exclusive read-only memory-mapped multi-window addressing for multi-gigabyte CSV/TSV and JSON Lines files, paired with UTF-8 key hashing, ASCII short-string pooling, Tiered PGO, and ReadyToRun Composite single-file publishing.
- **Multi-select column manager & alignment**: Redesigned `Manage Columns` dialog into a filterable 4-column multi-select table (`#`, three-state `Show`, `Column Name`, `Left / Center / Right` alignment) with batch context menu actions, header alignment submenu, and session persistence.
- **Highlight rules syntax reference & recent file context menu**: Added inline regex placeholder and right-aligned syntax examples popover in `Highlight Rules`, plus per-item right-click actions (`Open`, `Reveal in File Explorer`, `Copy Full Path`, `Remove from List`) on start-screen recent file cards.

### Changed
- **Zero-reflection containerless startup & embedded icon subset**: Removed `Autofac`, `Mapster`, `Newtonsoft.Json`, `DevExpressMvvm`, and full `RW.Icons.dll` in favor of compile-time `System.Text.Json` source generation, lightweight `[CallerMemberName]` MVVM, and a 55-icon embedded `RW.Icons` subset (`Win64_Installer.exe` reduced from `10.35 MB` to `~3.9 MB`).
- **Grid scrolling & layout resilience**: Eliminated white background flashes during rapid scrolling, widened scrollbars to `16px` with line-step arrow buttons and a `44 DIP` minimum thumb, refined dialog `Enter / Esc` popup-first keyboard handling, disabled low-risk single-tab/exit confirmation prompts by default, and hardened narrow-window (`MinWidth = 820`) toolbar/filter/status-bar layouts.
- **Dialog visual polish & destructive action safety**: Unified dialog layout and control styling across all dialogs, trimmed redundant hint copy and colloquial status strings, updated the `FastWpfGrid (Custom)` library label, and added warning confirmation dialogs (defaulting focus to Cancel) before clearing/removing recent files, deleting highlight rules, or resetting column layouts.

## [0.2.0] - 2026-12-25

### Added
- Rebuilt on **.NET 10** and **WPF** for both **Windows x64** and **Windows ARM64** (4-package release matrix: Inno Setup 7 framework-dependent installers and self-contained single-file portable executables).
- **Prefetched instant first-paint + multi-core SIMD indexing**:
  - Parallel CLI header prefetching during app startup and named-pipe single-instance file handoff.
  - 64-bit paged CSV/TSV engine (`FastDelimitedTableData`) over 32 MB byte chunks with `SearchValues<byte>` multi-core background indexing (`1.4+ GB/s`), sparse wide-row overflow support, and one-click **Stop** to browse partial loads immediately.
  - Multi-candidate encoding detection across UTF-8 (with/without BOM), GB18030/GBK, Big5, Shift-JIS, EUC-KR, Windows-1252, UTF-16 LE/BE, and UTF-32 LE/BE, plus automatic delimiter sniffing and one-click **Open As** override.
- **Streaming Excel & JSON Lines engines**:
  - Single-open `.xlsx` / `.xls` / `.xlsb` reader with instant 300-row first-paint, parallel background worksheet loading, priority preemption on sheet tab click, and `ExcelNumberFormat` formatting.
  - Streaming `Utf8JsonReader` `.jsonl` / `.ndjson` loader with dynamic column discovery across rows.
- **Zero-allocation `FastWpfGrid` bitmap renderer**:
  - Value-type `readonly struct FastGridCell`, single-pass `BitmapContext` rendering, ClearType / grayscale glyph caching, inline multi-line newline indicators (`↵`), even-pixel font zoom (`10`–`28`), and native Windows multi-touch pan/inertia/pinch-zoom.
- **Inspection & productivity tools**:
  - Multi-core background **Find** (`Ctrl+F`) with hit ordinal/total counters, **Row Filter** (`Ctrl+Shift+F`) with linear-time `NonBacktracking` regex, numeric-aware stable **Sort**, column manager, regex cell highlight rules, and $O(1)$ **Transpose**.
  - **Go To** popover (`Ctrl+G`), **Cell Detail** side panel (`F2`) with automatic JSON pretty-printing, live **Selection Statistics** (`Count / Sum / Avg / Min / Max`), **Follow Tail** mode for growing CSV logs, **Copy As** (`TSV / CSV / Markdown / JSON / SQL INSERT`), and **Export Current View** (`Ctrl+Shift+S`).
- **Desktop UX & theming**:
  - Hot-switchable **Dark / Light / System** themes with Windows 11 dark titlebar synchronization, hot-switchable **English / 简体中文** UI, multi-DPI optical-sized 15-frame app icon, and session/window placement persistence.
