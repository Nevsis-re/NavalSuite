param(
    [string]$Out,
    [string]$ManagedDir,
    [string]$CoreDir,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Out) { $Out = Join-Path $root 'out\NaSFoundation.dll' }
# 游戏目录由使用者提供：-ManagedDir / -CoreDir，或环境变量 NAVALART_DIR（游戏根目录）
$gameDir = if ($env:NAVALART_DIR) { $env:NAVALART_DIR } else { '' }
if (-not $ManagedDir) { if (-not $gameDir) { throw '请指定 -ManagedDir，或设置环境变量 NAVALART_DIR' }; $ManagedDir = Join-Path $gameDir 'NavalArt_Data\Managed' }
if (-not $CoreDir) { if (-not $gameDir) { throw '请指定 -CoreDir，或设置环境变量 NAVALART_DIR' }; $CoreDir = Join-Path $gameDir 'BepInEx\core' }

$csc = if ($env:NAVALSUITE_CSC) { $env:NAVALSUITE_CSC } else { '' }
$dotnet = if ($env:NAVALSUITE_DOTNET) { $env:NAVALSUITE_DOTNET } else { '' }
if (-not $csc) {
    $dc = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if ($dc) {
        if (-not $dotnet) { $dotnet = $dc.Source }
        $hit = Get-ChildItem (Join-Path (Split-Path $dc.Source -Parent) 'sdk\*\Roslyn\bincore\csc.dll') -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending | Select-Object -First 1
        if ($hit) { $csc = $hit.FullName }
    }
}
if (-not (Test-Path $csc)) { throw '找不到 csc.dll：请安装 .NET SDK，或用环境变量 NAVALSUITE_CSC 指定' }

$outDir = Split-Path -Parent $Out
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }

$src = @(Get-ChildItem (Join-Path $root 'src') -Filter '*.cs' -Recurse | ForEach-Object { $_.FullName })
$refs = @()
$refs += Get-ChildItem $ManagedDir -Filter '*.dll' | Where-Object { $_.Name -ne 'Assembly-CSharp.dll' } | ForEach-Object { $_.FullName }
$refs += Join-Path $CoreDir 'BepInEx.dll'
$refs += Join-Path $CoreDir '0Harmony.dll'

$rsp = Join-Path $outDir '_build_NaSFoundation.rsp'
$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine('/nologo')
[void]$sb.AppendLine('/target:library')
[void]$sb.AppendLine('/nostdlib+')
[void]$sb.AppendLine('/unsafe+')
[void]$sb.AppendLine('/optimize+')
[void]$sb.AppendLine('/langversion:latest')
[void]$sb.AppendLine('/nowarn:0169,0649,0414,0108,0618,0672,0067,0162,1591')
[void]$sb.AppendLine('/out:"' + $Out + '"')
foreach ($r in $refs) { [void]$sb.AppendLine('/r:"' + $r + '"') }
foreach ($s in $src) { [void]$sb.AppendLine('"' + $s + '"') }
[IO.File]::WriteAllText($rsp, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))

$sw = [Diagnostics.Stopwatch]::StartNew()
$output = & $dotnet $csc "@$rsp" 2>&1
$sw.Stop()
$errors = @($output | Where-Object { $_ -match ': error ' })
$warnings = @($output | Where-Object { $_ -match ': warning ' })
if (-not $Quiet) {
    "files=$($src.Count) refs=$($refs.Count) errors=$($errors.Count) warnings=$($warnings.Count) time=$([int]$sw.Elapsed.TotalSeconds)s"
}
if ($errors.Count -gt 0) {
    $output | Select-Object -First 40
    exit 1
}
if (-not (Test-Path $Out)) { 'no output'; exit 1 }
"OK -> $Out ($((Get-Item $Out).Length) bytes)"
