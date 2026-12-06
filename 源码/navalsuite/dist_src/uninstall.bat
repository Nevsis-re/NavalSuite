@echo off
setlocal EnableExtensions
chcp 65001 >nul
title NavalSuite Uninstaller

set "PACK=%~dp0"

where powershell >nul 2>nul
if errorlevel 1 (
    echo.
    echo ERROR: Windows PowerShell was not found. Cannot continue.
    pause
    exit /b 1
)

rem All paths are relative to this package; the game folder is entered by the user.
powershell -NoProfile -ExecutionPolicy Bypass -File "%PACK%tools\uninstall.ps1" %*
set "RC=%ERRORLEVEL%"

echo.
if not "%RC%"=="0" echo Uninstaller ended with code %RC%.
pause
exit /b %RC%
