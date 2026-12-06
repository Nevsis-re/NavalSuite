param(
    [string]$Out = "",
    [string]$ManagedDir = "",
    [string]$CoreDir = "",
    [string]$Only = "",
    [switch]$Quiet,
    [switch]$SingleAssembly
)

$ErrorActionPreference = 'Stop'

$root    = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
# 游戏目录由使用者提供：-ManagedDir / -CoreDir，或环境变量 NAVALART_DIR（游戏根目录）
$gameDir = if ($env:NAVALART_DIR) { $env:NAVALART_DIR } else { '' }
$managed = if ($ManagedDir) { $ManagedDir } elseif ($gameDir) { Join-Path $gameDir 'NavalArt_Data\Managed' } else { '' }
$core    = if ($CoreDir)    { $CoreDir }    elseif ($gameDir) { Join-Path $gameDir 'BepInEx\core' }    else { '' }
if (-not $managed -or -not $core) {
    throw '请指定游戏目录：-ManagedDir "<游戏>\NavalArt_Data\Managed" -CoreDir "<游戏>\BepInEx\core"，或设置环境变量 NAVALART_DIR=<游戏目录>'
}
$outDir  = if ($Out) { $Out } else { Join-Path $root 'out' }
$csc     = if ($env:NAVALSUITE_CSC) { $env:NAVALSUITE_CSC } else { '' }
$dotnet  = if ($env:NAVALSUITE_DOTNET) { $env:NAVALSUITE_DOTNET } else { '' }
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

if (!(Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

# BepInEx + Harmony
$coreRefs = @(
    (Join-Path $core 'BepInEx.dll'),
    (Join-Path $core '0Harmony.dll')
)
foreach ($p in $coreRefs) { if (!(Test-Path $p)) { throw "missing core dll: $p" } }

# game assemblies
$refs = @()
$refs += (Get-ChildItem $managed -Filter *.dll -File | ForEach-Object { $_.FullName } | Where-Object { $_.Name -ne 'Assembly-CSharp.dll' })
if ($refs.Count -eq 0) { throw "no game dll under $managed" }

$common = @(
    '/nologo', '/target:library', '/nostdlib+', '/unsafe+', '/optimize+', '/langversion:latest',
    '/nowarn:0169,0649,0414,0108,0618,0672,0067,0162,1591'
)

# target: name, source dirs (relative), dll deps (assembly names built earlier)
$targets = @(
    @{ Name = 'suilt.NavalSuite.Core';    Dirs = @('Core', 'Modules\Data', 'Modules\Ui');                     Deps = @() },
    @{ Name = 'suilt.NavalSuite.Radar';   Dirs = @('Modules\Radar');                                          Deps = @('suilt.NavalSuite.Core') },
    @{ Name = 'suilt.NavalSuite.Weapons'; Dirs = @('Modules\Weapons', 'Modules\Missiles');                    Deps = @('suilt.NavalSuite.Core', 'suilt.NavalSuite.Radar') },
    @{ Name = 'suilt.NavalSuite.Air';     Dirs = @('Modules\AirPlus');                                        Deps = @('suilt.NavalSuite.Core', 'suilt.NavalSuite.Weapons', 'suilt.NavalSuite.Radar') },
    @{ Name = 'suilt.NavalSuite.Builder'; Dirs = @('Modules\Builder');                                        Deps = @('suilt.NavalSuite.Core') },
    @{ Name = 'suilt.NavalSuite.Perf';    Dirs = @('Modules\Perf');                                           Deps = @('suilt.NavalSuite.Core') },
    @{ Name = 'suilt.NavalSuite.Tactics'; Dirs = @('Modules\Tactics', 'Modules\Wingman');                     Deps = @('suilt.NavalSuite.Core', 'suilt.NavalSuite.Radar') },
    @{ Name = 'suilt.NavalSuite';         Dirs = @('Bootstrap');                                              Deps = @('suilt.NavalSuite.Core', 'suilt.NavalSuite.Radar', 'suilt.NavalSuite.Weapons', 'suilt.NavalSuite.Air', 'suilt.NavalSuite.Builder', 'suilt.NavalSuite.Perf', 'suilt.NavalSuite.Tactics') }
)

if ($SingleAssembly) {
    $targets = @(
        @{ Name = 'NavalSuite'; Dirs = @('Core', 'Modules\Data', 'Modules\Ui', 'Modules\Radar', 'Modules\Weapons', 'Modules\Missiles', 'Modules\AirPlus', 'Modules\Builder', 'Modules\Perf', 'Modules\Tactics', 'Modules\Wingman', 'Bootstrap'); Deps = @() }
    )
}

function Get-Sources([string[]]$dirs) {
    $list = New-Object System.Collections.Generic.List[string]
    foreach ($d in $dirs) {
        $full = Join-Path $root $d
        if (!(Test-Path $full)) { continue }
        Get-ChildItem $full -Recurse -Filter *.cs -File |
            Where-Object { $_.FullName -notmatch '\\(out|obj|_legacy|tests|tools)\\' } |
            Sort-Object FullName |
            ForEach-Object { $list.Add($_.FullName) }
    }
    return ,$list
}

$totalBytes = 0
$results = @()

foreach ($t in $targets) {
    if ($Only -and $Only -ne $t.Name) { continue }

    $src = Get-Sources $t.Dirs
    if ($src.Count -eq 0) {
        Write-Host ("skip {0}: no sources" -f $t.Name) -ForegroundColor DarkYellow
        continue
    }

    $dllPath = Join-Path $outDir ($t.Name + '.dll')
    $rspPath = Join-Path $outDir ('_build_' + $t.Name + '.rsp')

    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($a in $common) { $lines.Add($a) }
    $lines.Add('/out:"' + $dllPath + '"')
    foreach ($r in $refs)   { $lines.Add('/r:"' + $r + '"') }
    foreach ($r in $coreRefs) { $lines.Add('/r:"' + $r + '"') }
    foreach ($dep in $t.Deps) {
        $depPath = Join-Path $outDir ($dep + '.dll')
        if (!(Test-Path $depPath)) { throw "dependency $dep not built yet for $($t.Name)" }
        $lines.Add('/r:"' + $depPath + '"')
    }
    foreach ($f in $src) { $lines.Add('"' + $f + '"') }
    [IO.File]::WriteAllLines($rspPath, $lines, (New-Object Text.UTF8Encoding($false)))

    $sw = [Diagnostics.Stopwatch]::StartNew()
    $log = & $dotnet exec $csc ('@' + $rspPath) 2>&1
    $code = $LASTEXITCODE
    $sw.Stop()

    $errors = @($log | Where-Object { $_ -match ': error ' })
    $warns  = @($log | Where-Object { $_ -match ': warning ' })

    if ($code -ne 0 -or $errors.Count -gt 0) {
        Write-Host ("{0}: files={1} errors={2} warnings={3} time={4:N1}s" -f $t.Name, $src.Count, $errors.Count, $warns.Count, $sw.Elapsed.TotalSeconds) -ForegroundColor Red
        $errors | Select-Object -First 40 | ForEach-Object { Write-Host ("  " + $_) -ForegroundColor Red }
        exit 1
    }

    $size = (Get-Item $dllPath).Length
    $totalBytes += $size
    $results += [pscustomobject]@{ Name = $t.Name; Dll = $dllPath; Files = $src.Count; Warnings = $warns.Count; Bytes = $size; Seconds = $sw.Elapsed.TotalSeconds }
    if (!$Quiet) {
        Write-Host ("{0}: files={1} errors=0 warnings={2} time={3:N1}s -> {4:N0} bytes" -f $t.Name, $src.Count, $warns.Count, $sw.Elapsed.TotalSeconds, $size) -ForegroundColor Green
    }
}

if ($results.Count -eq 0) { throw "nothing built" }

Write-Host ("OK -> {0} assemblies, {1:N0} bytes total" -f $results.Count, $totalBytes) -ForegroundColor Cyan
foreach ($r in $results) { Write-Host ("  {0,-26} {1,9:N0}" -f $r.Name, $r.Bytes) }
