@echo off
chcp 65001 >nul
echo Starting batch publish for SimpleExcelViewer (.NET 10, x64 + ARM64)...

set "FinalOutDir=bin"
set "TempDir=bin\Temp"

if exist "%FinalOutDir%" rd /s /q "%FinalOutDir%"
mkdir "%FinalOutDir%"

echo.
echo [1/5] Building: Self-Contained Single-File - x64
dotnet publish SimpleExcelViewer\SimpleExcelViewer.csproj -c Release -f net10.0-windows -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:IncludeNativeLibrariesForSelfExtract=true -o "%TempDir%"
if errorlevel 1 exit /b %errorlevel%
move /y "%TempDir%\SimpleExcelViewer.exe" "%FinalOutDir%\SimpleExcelViewer_x64_Portable.exe"
if exist "%TempDir%\README.md" copy /y "%TempDir%\README.md" "%FinalOutDir%\README.md" >nul
rd /s /q "%TempDir%"

echo.
echo [2/5] Building: Self-Contained Single-File - ARM64
dotnet publish SimpleExcelViewer\SimpleExcelViewer.csproj -c Release -f net10.0-windows -r win-arm64 -p:SelfContained=true -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:IncludeNativeLibrariesForSelfExtract=true -o "%TempDir%"
if errorlevel 1 exit /b %errorlevel%
move /y "%TempDir%\SimpleExcelViewer.exe" "%FinalOutDir%\SimpleExcelViewer_arm64_Portable.exe"
rd /s /q "%TempDir%"

echo.
echo [3/5] Building: Framework-Dependent Single-File - x64
dotnet publish SimpleExcelViewer\SimpleExcelViewer.csproj -c Release -f net10.0-windows -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:PublishReadyToRun=true -o "%TempDir%"
if errorlevel 1 exit /b %errorlevel%
move /y "%TempDir%\SimpleExcelViewer.exe" "%FinalOutDir%\SimpleExcelViewer_x64.exe"
rd /s /q "%TempDir%"

echo.
echo [4/5] Building: Framework-Dependent Single-File - ARM64
dotnet publish SimpleExcelViewer\SimpleExcelViewer.csproj -c Release -f net10.0-windows -r win-arm64 -p:SelfContained=false -p:PublishSingleFile=true -p:PublishReadyToRun=true -o "%TempDir%"
if errorlevel 1 exit /b %errorlevel%
move /y "%TempDir%\SimpleExcelViewer.exe" "%FinalOutDir%\SimpleExcelViewer_arm64.exe"
rd /s /q "%TempDir%"

echo.
echo [5/5] Building: AnyCPU Release
dotnet publish SimpleExcelViewer\SimpleExcelViewer.csproj -c Release -f net10.0-windows --no-self-contained -o "%FinalOutDir%\Release"
if errorlevel 1 exit /b %errorlevel%

echo.
echo =========================================
echo All publishing and building completed!
echo Output directory: %FinalOutDir%
echo   - Portable (Self-Contained)   : x64 ^& arm64
echo   - Framework-Dependent         : x64 ^& arm64
echo   - AnyCPU Release build        : bin\Release\
echo =========================================
pause
