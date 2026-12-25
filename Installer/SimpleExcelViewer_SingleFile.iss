; SimpleExcelViewer_SingleFile.iss - 安装 SingleFile x64 / ARM64 版

#include "Common.iss"

[Setup]
OutputBaseFilename={#MyAppName2}_SingleFile_v{#MyAppVersion}_Installer

[Files]
Source: "{#MyPublishDir}\SimpleExcelViewer_arm64.exe"; DestDir: "{app}"; DestName: "{#MyAppExeName}"; Check: IsArm64; Flags: ignoreversion solidbreak
Source: "{#MyPublishDir}\SimpleExcelViewer_x64.exe"; DestDir: "{app}"; DestName: "{#MyAppExeName}"; Check: not IsArm64; Flags: ignoreversion
