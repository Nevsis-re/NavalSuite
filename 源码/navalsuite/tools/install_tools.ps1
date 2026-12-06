# Install the wiki-data scripts into the game folder so they can be run by hand.
# Layout it produces:
#   <旧项目根>\生成百科数据.cmd        <- double-click wrapper
#   <旧项目根>\tools\mode_fill.ps1     <- CSV -> _wiki_defaults.txt (mode)
#   <旧项目根>\tools\part_index.ps1    <- per-part model matching -> _part_index/_part_values
#   <旧项目根>\data\wiki_*.csv         <- scraped data
# Note: both scripts derive their root as "parent of parent of script path",
# so they MUST live in <game>\tools\ and the csv in <game>\data\.
param(
    [string] $Src = '',
    [string] $Dst = '<旧项目根>'
)

Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Src)) { $Src = Split-Path -Parent $PSScriptRoot }

$toolsDst = Join-Path $Dst 'tools'
$dataDst  = Join-Path $Dst 'data'
if (-not (Test-Path $toolsDst)) { [void][IO.Directory]::CreateDirectory($toolsDst) }
if (-not (Test-Path $dataDst))  { [void][IO.Directory]::CreateDirectory($dataDst) }

$utf8Bom = New-Object System.Text.UTF8Encoding($true)
$utf8    = New-Object System.Text.UTF8Encoding($false)
$copied  = 0

# 1. scripts -> <game>\tools\
$srcTools = Join-Path $Src 'tools'
if (Test-Path $srcTools) {
    $files = [IO.Directory]::GetFiles($srcTools, '*.ps1', 'TopDirectoryOnly')
    foreach ($f in $files) {
        $name = [IO.Path]::GetFileName($f)
        if ($name -eq 'install_editor.ps1') { continue }
        if ($name -eq 'install_tools.ps1') { continue }
        $txt = [IO.File]::ReadAllText($f)
        [IO.File]::WriteAllText((Join-Path $toolsDst $name), $txt, $utf8Bom)
        $copied++
    }
}

# 2. data csv -> <game>\data\
$srcData = Join-Path $Src 'data'
if (Test-Path $srcData) {
    $csvs = [IO.Directory]::GetFiles($srcData, 'wiki_*.csv', 'TopDirectoryOnly')
    foreach ($f in $csvs) {
        $name = [IO.Path]::GetFileName($f)
        [IO.File]::WriteAllText((Join-Path $dataDst $name), [IO.File]::ReadAllText($f), $utf8)
        $copied++
    }
}

# 3. wrapper cmd at game root
$cmd = @'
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
'@
$cmdName = [string]([char]0x751F) + [char]0x6210 + [char]0x767E + [char]0x79D1 + [char]0x6570 + [char]0x636E + '.cmd'
[IO.File]::WriteAllText((Join-Path $Dst $cmdName), ($cmd -replace "`r`n", "`r`n"), $utf8)

"tools installed: $copied file(s) -> $Dst"
"wrapper: " + (Join-Path $Dst $cmdName)
