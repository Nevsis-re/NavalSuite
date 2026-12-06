@echo off
setlocal EnableExtensions
chcp 65001 >nul
title NavalSuite Test Pack Installer

set "PACK=%~dp0"

where powershell >nul 2>nul
if errorlevel 1 (
    echo.
    echo ERROR: Windows PowerShell was not found. Cannot continue.
    pause
    exit /b 1
)

powershell -NoProfile -ExecutionPolicy Bypass -File "%PACK%tools\install.ps1" %*
set "RC=%ERRORLEVEL%"

echo.
if not "%RC%"=="0" echo Installer ended with code %RC%.
pause
exit /b %RC%
