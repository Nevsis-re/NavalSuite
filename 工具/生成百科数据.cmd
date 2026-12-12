@echo off
chcp 65001 >nul
echo ============================================
echo  Naval Suite - wiki data pipeline
echo ============================================
echo.
echo [1/2] aggregate wiki_*.csv into _wiki_defaults.txt ...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\mode_fill.ps1"
if errorlevel 1 goto fail
echo.
echo [2/2] match per-part models into _part_index.txt / _part_values.txt ...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\part_index.ps1"
if errorlevel 1 goto fail
echo.
echo Done. Output: BepInEx\config\NavalSuite\
goto end
:fail
echo.
echo FAILED - see the message above.
:end
echo.
pause