param(
    [string]$Out = "",
    [string]$ManagedDir = "",
    [string]$CoreDir = "",
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
# 游戏目录由使用者提供：-ManagedDir / -CoreDir，或环境变量 NAVALART_DIR（游戏根目录）
$gameDir = if ($env:NAVALART_DIR) { $env:NAVALART_DIR } else { '' }
$managed = if ($ManagedDir) { $ManagedDir } elseif ($gameDir) { Join-Path $gameDir 'NavalArt_Data\Managed' } else { '' }
$core = if ($CoreDir) { $CoreDir } elseif ($gameDir) { Join-Path $gameDir 'BepInEx\core' } else { '' }
if (-not $managed -or -not $core) { throw '请指定游戏目录：-ManagedDir / -CoreDir，或设置环境变量 NAVALART_DIR' }
$outDir = if ($Out) { $Out } else { Join-Path $root 'out' }
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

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

$files = @(Get-ChildItem -Path $root -Recurse -Filter *.cs -File |
    Where-Object { $_.FullName -notmatch '\\out\\' -and $_.FullName -notmatch '\\obj\\' } |
    Sort-Object FullName | ForEach-Object { $_.FullName })
if ($files.Count -eq 0) { throw "no .cs files under $root" }

$refs = New-Object System.Collections.Generic.List[string]
Get-ChildItem -Path $managed -Filter *.dll -File | ForEach-Object {
    if ($_.Name -ne 'Assembly-CSharp.dll' -or $true) { $refs.Add(('"/r:' + $_.FullName + '"')) }
}
foreach ($extra in @((Join-Path $core 'BepInEx.dll'), (Join-Path $core '0Harmony.dll'))) {
    if (Test-Path $extra) { $refs.Add(('"/r:' + $extra + '"')) }
}

$rsp = Join-Path $outDir '_build.rsp'
$dll = Join-Path $outDir 'suilt.RgbLight.dll'
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('/nologo')
$lines.Add('/target:library')
$lines.Add('/nostdlib+')
$lines.Add('/unsafe+')
$lines.Add('/optimize+')
$lines.Add('/langversion:latest')
$lines.Add('/nowarn:0169,0649,0414,0108,0618,0672,0067,0162,1591')
$lines.Add(('"/out:' + $dll + '"'))
foreach ($r in $refs) { $lines.Add($r) }
foreach ($f in $files) { $lines.Add(('"' + $f + '"')) }
[IO.File]::WriteAllLines($rsp, $lines, (New-Object System.Text.UTF8Encoding($false)))

$sw = [Diagnostics.Stopwatch]::StartNew()
$output = & $dotnet exec $csc "@$rsp" 2>&1
$sw.Stop()
$errors = @($output | Where-Object { $_ -match ': error ' })
$warnings = @($output | Where-Object { $_ -match ': warning ' })
if (-not $Quiet) { "files=$($files.Count) refs=$($refs.Count) errors=$($errors.Count) warnings=$($warnings.Count) time=$([int]$sw.Elapsed.TotalSeconds)s" }
if ($errors.Count -gt 0) {
    $errors | Select-Object -First 40 | ForEach-Object { $_ }
    exit 1
}
"OK -> $dll ($((Get-Item $dll).Length) bytes)"
