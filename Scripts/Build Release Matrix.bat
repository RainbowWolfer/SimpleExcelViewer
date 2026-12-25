@echo off
setlocal EnableExtensions
chcp 65001 >nul
title Build 4-Package Release Matrix - SimpleExcelViewer

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build Release Matrix.ps1" %*
set "EXIT_CODE=%errorlevel%"

if "%~1" NEQ "--no-pause" pause
exit /b %EXIT_CODE%
