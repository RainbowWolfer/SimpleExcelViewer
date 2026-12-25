# Security Policy

## Supported Versions

Only the latest release of **Simple Excel Viewer** receives security updates and bug fixes. Please make sure you are running the most recent version from [GitHub Releases](https://github.com/RainbowWolfer/SimpleExcelViewer/releases/latest).

| Version | Supported |
| --- | --- |
| Latest Release | :white_check_mark: |
| Older Releases | :x: |

## Offline Design & Local Data

- **100% Offline**: Simple Excel Viewer makes zero network requests, collects zero telemetry, and runs no background update services.
- **Read-Only File Access**: Inspected table files are opened strictly in read-only mode (`FileAccess.Read`, `FileShare.ReadWrite`) and are never modified in place.
- **ReDoS Protection**: User-supplied regular expressions in Row Filter and Highlight Rules use `.NET`'s linear-time `RegexOptions.NonBacktracking` engine (with bounded timeouts on fallback patterns) so untrusted data or complex patterns cannot lock up the app.
- **Local Configuration**: Session history, recent file paths, and UI preferences are stored locally on your PC under `%LOCALAPPDATA%\RainbowWolfer\SimpleExcelViewer\`.

## Reporting a Vulnerability

If you discover a security vulnerability (such as unsafe parser behavior on malformed files, path/pipe handling issues, or denial-of-service bypasses), **please do not open a public GitHub issue**.

Instead, please report it privately via GitHub's [Private Vulnerability Reporting](https://github.com/RainbowWolfer/SimpleExcelViewer/security/advisories/new) (if enabled on the repository) or contact **@RainbowWolfer** directly through GitHub profile contact channels. We will review and respond as promptly as possible.
