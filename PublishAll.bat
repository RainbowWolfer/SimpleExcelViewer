@echo off
setlocal EnableExtensions
chcp 65001 >nul
title PublishAll - SimpleExcelViewer (Win64 + ARM64 Release Matrix)

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Scripts\Build Release Matrix.ps1" %*
set "EXIT_CODE=%errorlevel%"

if "%~1" NEQ "--no-pause" pause
exit /b %EXIT_CODE%
