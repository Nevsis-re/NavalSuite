param(
    [string]$Out,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Out) { $Out = Join-Path $root '..\out\NaSLauncher.exe' }
$outDir = Split-Path -Parent ([IO.Path]::GetFullPath($Out))
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "找不到 .NET Framework csc.exe：$csc" }

# 程序集接口补丁要用 Mono.Cecil：优先用启动器目录下随包的，其次用游戏 BepInEx\core 里的。
$cecil = $null
$cecilCands = @(
    (Join-Path $root 'lib\Mono.Cecil.dll'),
    (Join-Path $root 'Mono.Cecil.dll')
)
if ($env:NAVALART_DIR) { $cecilCands += (Join-Path $env:NAVALART_DIR 'BepInEx\core\Mono.Cecil.dll') }
foreach ($c in $cecilCands) { if (Test-Path $c) { $cecil = $c; break } }

$src = @(Get-ChildItem $root -Filter '*.cs' | ForEach-Object { $_.FullName })
if (-not $cecil) {
    $src = @($src | Where-Object { [IO.Path]::GetFileName($_) -ne 'CspPatcher.cs' })
    'warn: 找不到 Mono.Cecil.dll，"程序集接口" 页不会编进启动器'
}

$refs = @(
    'System.dll',
    'System.Core.dll',
    'System.Windows.Forms.dll',
    'System.Drawing.dll',
    'System.IO.Compression.dll',
    'System.IO.Compression.FileSystem.dll'
)
if ($cecil) { $refs += $cecil }

$args = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/langversion:4',
    ('/out:"' + ([IO.Path]::GetFullPath($Out)) + '"'))
foreach ($r in $refs) { $args += ('/r:' + $r) }
$args += $src

$output = & $csc $args 2>&1
$errors = @($output | Where-Object { $_ -match ': error ' })
$warnings = @($output | Where-Object { $_ -match ': warning ' })
if (-not $Quiet) { "files=$($src.Count) errors=$($errors.Count) warnings=$($warnings.Count)" }
if ($errors.Count -gt 0) {
    $output | Select-Object -First 40
    exit 1
}
if (-not (Test-Path $Out)) { 'no output'; exit 1 }
"OK -> $([IO.Path]::GetFullPath($Out)) ($((Get-Item $Out).Length) bytes)"
