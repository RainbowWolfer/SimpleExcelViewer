# Contributing to Simple Excel Viewer

Thank you for your interest in contributing to **Simple Excel Viewer**!

> **Project Philosophy**: Simple Excel Viewer is an opinionated, dogfooded read-only table viewer built around one uncompromising priority: **render the first screen of any table file as fast as possible** without per-cell heap allocations or UI thread stalls. Bug fixes, tricky encoding/CSV edge cases, performance wins, translations, and clean UX improvements are very welcome. For larger architectural changes or new format proposals, please open an issue or discussion first so we can align before you invest time coding.

## Development Environment

- **OS**: Windows 10 (19041+) or Windows 11 (`x64` or `ARM64`)
- **SDK**: [.NET 10 SDK](https://dotnet.microsoft.com/download) (C# 14)
- **IDE**: Visual Studio 2026 or JetBrains Rider (with WPF desktop workload)
- **Optional (Installer)**: [Inno Setup 7](https://jrsoftware.org/isinfo.php)

### Local NuGet Packages

This repository includes a local NuGet feed configured in `nuget.config` pointing to `./Nugets`. Running `dotnet restore SimpleExcelViewer.slnx` automatically resolves both public NuGet dependencies and bundled `RW.*` packages.

*(Note: Self-hosted WPF MCP diagnostic probes are conditionally referenced only when `Configuration == 'Debug'` and are verified to leave zero probe DLLs in `Release` outputs.)*

## Code Style & Performance Gates

Please follow the rules enforced by `.editorconfig` and `AGENTS.md`:

1. **Indentation & Encoding**: **Tabs** (width 4), **CRLF**, and **UTF-8 without BOM** across `.cs`, `.xaml`, and `.iss` files.
2. **Braces & Namespaces**: **K&R same-line opening braces** (`csharp_new_line_before_open_brace = none`) and file-scoped namespaces (`namespace SimpleExcelViewer.Models;`).
3. **Explicit Types**: Use explicit local variable types instead of `var` (`csharp_style_var_* = false`), paired with target-typed `new(...)` and collection expressions `[]`.
4. **Zero-Allocation Hot Paths**: Never introduce reference-type per-cell wrappers, `string.Split` allocations inside `FastWpfGrid` render passes, or unthrottled cross-thread UI notifications during background parsing.
5. **Even FontSize Scale**: All UI font sizes and icon optical sizes must use positive even integers (`10 / 12 / 14 / 16 / 18 / 20 / 24 / 28`) for crisp multi-DPI pixel snapping.
6. **Zero Warnings Gate**: Every change must build with **0 Warnings, 0 Errors** (`-warnaserror`) and pass all xUnit tests in `SimpleExcelViewer.Tests`.

## Pull Request Workflow

1. **Fork & Clone** the repository.
2. **Create a branch** from `main`:
   ```bash
   git checkout -b fix/your-topic
   ```
3. **Build and test** before committing:
   ```powershell
   dotnet build SimpleExcelViewer.slnx -c Release -warnaserror
   dotnet test SimpleExcelViewer.slnx -c Release
   ```
4. **Open a Pull Request** targeting `main` and fill out the PR template (include benchmark numbers from `SimpleExcelViewer.Benchmarks` if your change touches parsing, search, or grid rendering).

## Localization & Embedded Icons

- **Localization**: UI strings live in `SimpleExcelViewer/Localization/Strings.cs` (`Strings.English` and `Strings.ChineseSimplified`), verified for key parity by unit tests, and support live hot-switching through `LocalizationManager`.
- **Icons**: Only the referenced `RW.Icons` subset is embedded under `SimpleExcelViewer/Icons/`. After adding, changing, or removing an icon in XAML or C#, run `powershell -NoProfile -ExecutionPolicy Bypass -File "Scripts\Sync Icons.ps1"` (enforced in CI via `-CheckOnly`).

## Code of Conduct

Please review our [Code of Conduct](CODE_OF_CONDUCT.md) before participating.
