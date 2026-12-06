@echo off
chcp 65001 >nul
rem 配置表编辑器：双击即可打开图形界面
rem 需要 .NET Framework 4.x（Windows 自带），不需要装任何东西
powershell -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0editor.ps1" %*
if errorlevel 1 pause
