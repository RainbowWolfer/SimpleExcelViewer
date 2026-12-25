@echo off
setlocal EnableExtensions
title Build Installer - SimpleExcelViewer

set "SCRIPT_DIR=%~dp0"
cd /d "%SCRIPT_DIR%"
if errorlevel 1 (
    echo [ERROR] Failed to change directory to: %SCRIPT_DIR%
    goto :Fail
)

set "NO_PAUSE=0"
set "APP_VERSION="
set "TARGET_ARCH=x64"
set "BUILD_OUTPUT_DIR="

:ParseArgs
if "%~1"=="" goto :AfterArgs
if /I "%~1"=="--no-pause" (
    set "NO_PAUSE=1"
    shift
    goto :ParseArgs
)
if /I "%~1"=="--version" (
    set "APP_VERSION=%~2"
    shift
    shift
    goto :ParseArgs
)
if /I "%~1"=="--arch" (
    set "TARGET_ARCH=%~2"
    shift
    shift
    goto :ParseArgs
)
if /I "%~1"=="--input-dir" (
    set "BUILD_OUTPUT_DIR=%~2"
    shift
    shift
    goto :ParseArgs
)
shift
goto :ParseArgs
:AfterArgs

set "ISS_FILE=%SCRIPT_DIR%SimpleExcelViewer.iss"
if defined BUILD_OUTPUT_DIR (
    set "PUBLISH_EXE=%BUILD_OUTPUT_DIR%\SimpleExcelViewer.exe"
) else (
    set "PUBLISH_EXE=%SCRIPT_DIR%..\bin\Publish\win-%TARGET_ARCH%\SimpleExcelViewer.exe"
)

if not exist "%PUBLISH_EXE%" (
    echo [ERROR] Publish output not found:
    echo         %PUBLISH_EXE%
    echo         Run "PublishAll.bat" or "Scripts\Build Release Matrix.bat" first.
    goto :Fail
)

set "ISCC_EXE="
if not defined ISCC_EXE if exist "%ProgramFiles%\Inno Setup 7\ISCC.exe" set "ISCC_EXE=%ProgramFiles%\Inno Setup 7\ISCC.exe"
if not defined ISCC_EXE if exist "%ProgramFiles(x86)%\Inno Setup 7\ISCC.exe" set "ISCC_EXE=%ProgramFiles(x86)%\Inno Setup 7\ISCC.exe"
if not defined ISCC_EXE if exist "%LocalAppData%\Programs\Inno Setup 7\ISCC.exe" set "ISCC_EXE=%LocalAppData%\Programs\Inno Setup 7\ISCC.exe"
if not defined ISCC_EXE (
    for /f "delims=" %%I in ('where iscc 2^>nul') do (
        if not defined ISCC_EXE set "ISCC_EXE=%%I"
    )
)

if not defined ISCC_EXE (
    echo [ERROR] Inno Setup 7 compiler ^(ISCC.exe^) not found.
    echo         Install Inno Setup 7 from https://jrsoftware.org/isdl.php and retry.
    goto :Fail
)

set "ISCC_ARGS="/DTargetArch=%TARGET_ARCH%""
if defined APP_VERSION set "ISCC_ARGS=%ISCC_ARGS% "/DMyAppVersion=%APP_VERSION%""
if defined BUILD_OUTPUT_DIR set "ISCC_ARGS=%ISCC_ARGS% "/DBuildOutputDir=%BUILD_OUTPUT_DIR%""

echo [INFO] Compiling installer: %ISS_FILE%
echo [INFO] Compiler: %ISCC_EXE%
echo [INFO] Arch:     %TARGET_ARCH%
if defined APP_VERSION echo [INFO] Version:  %APP_VERSION%
if defined BUILD_OUTPUT_DIR echo [INFO] InputDir: %BUILD_OUTPUT_DIR%
echo.

"%ISCC_EXE%" %ISCC_ARGS% "%ISS_FILE%"
if errorlevel 1 (
    echo.
    echo [ERROR] Installer compilation failed.
    goto :Fail
)

echo.
echo ==========================================
echo [SUCCESS] Installer build finished.
echo ==========================================
goto :End

:Fail
echo.
echo [FAILED] Script stopped with errors.
if "%NO_PAUSE%"=="0" pause
endlocal
exit /b 1

:End
echo.
if "%NO_PAUSE%"=="0" pause
endlocal
exit /b 0
