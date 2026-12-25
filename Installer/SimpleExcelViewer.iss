; SimpleExcelViewer.iss - 框架依赖版 ReadyToRun 安装包 (Win64 / ARM64)

#include "Common.iss"

[Files]
Source: "{#BuildOutputDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
