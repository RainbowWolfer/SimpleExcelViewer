; SimpleExcelViewer.iss - 安装 bin\Release（AnyCPU 多文件版）

#include "Common.iss"

[Setup]
OutputBaseFilename={#MyAppName2}_v{#MyAppVersion}_Installer

[Files]
Source: "{#MyPublishDir}\Release\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs