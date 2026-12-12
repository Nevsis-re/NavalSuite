@echo off
chcp 65001 >nul
rem Restore NavalSuite patched Assembly-CSharp.dll after FA18 demo installer overwrote it.
rem Keep demo's NAModToolCore.dll (that is where the demo logic lives).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\fix-demo-overwrite.ps1" %*
if errorlevel 1 pause
