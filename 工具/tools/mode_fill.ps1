# Aggregate wiki CSVs into "most common value" (mode) defaults.
# ASCII-only on purpose: PS 5.1 reads BOM-less files as GBK, so avoid non-ASCII here.
param(
    [string] $DataDir = '',
    [string] $OutDir  = '<游戏目录>\BepInEx\config\NavalSuite',
    [switch] $Quiet
)

Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($DataDir)) {
    $root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
    $DataDir = Join-Path $root 'data'
}

Write-Host "data dir: $DataDir"
if (-not (Test-Path $DataDir)) { throw "data dir not found: $DataDir" }

function Get-Mode {
    param([double[]] $Values, [double] $Bin)
    if ($null -eq $Values -or $Values.Count -eq 0) { return $null }
    if ($Bin -le 0) { $Bin = 1.0 }
    $buckets = @{}
    foreach ($v in $Values) {
        if ([double]::IsNaN($v) -or [double]::IsInfinity($v)) { continue }
        $b = [math]::Round($v / $Bin) * $Bin
        if ($b -le 0) { continue }
        if ($buckets.ContainsKey($b)) { $buckets[$b] = $buckets[$b] + 1 } else { $buckets[$b] = 1 }
    }
    if ($buckets.Count -eq 0) { return $null }
    $best = $null; $bestCount = 0
    foreach ($k in ($buckets.Keys | Sort-Object)) {
        if ($buckets[$k] -gt $bestCount) { $bestCount = $buckets[$k]; $best = $k }
    }
    return [pscustomobject]@{ Value = $best; Count = $bestCount; Total = $Values.Count }
}

function Get-Num {
    param($Row, [string] $Name)
    $v = $Row.$Name
    if ($null -eq $v) { return $null }
    $s = ([string]$v).Trim()
    if ($s.Length -eq 0) { return $null }
    $m = [regex]::Match($s, '[-+]?\d+(?:[.,]\d+)?')
    if (-not $m.Success) { return $null }
    $t = $m.Value -replace ',', '.'
    $d = 0.0
    if ([double]::TryParse($t, [ref]$d)) { return $d }
    return $null
}

# category -> column -> bin size
$spec = @{
    'gun'  = @{ 'range_km' = 1.0; 'intercept_pct' = 5.0; 'ammo' = 10.0; 'rate_rpm' = 10.0; 'caliber_mm' = 10.0 }
    'ciws' = @{ 'range_km' = 1.0; 'intercept_pct' = 5.0; 'ammo' = 10.0; 'rate_rpm' = 10.0; 'caliber_mm' = 5.0 }
    'aa'   = @{ 'range_km' = 1.0; 'intercept_pct' = 5.0; 'ammo' = 10.0; 'rate_rpm' = 10.0; 'caliber_mm' = 10.0 }
    'asm'  = @{ 'range_km' = 10.0; 'intercept_pct' = 5.0; 'ammo' = 1.0; 'speed_mach' = 0.5; 'warhead_kg' = 50.0 }
    'sam'  = @{ 'range_km' = 5.0; 'intercept_pct' = 5.0; 'ammo' = 1.0; 'speed_mach' = 0.5; 'warhead_kg' = 10.0 }
    'lacm' = @{ 'range_km' = 50.0; 'intercept_pct' = 5.0; 'ammo' = 1.0; 'speed_mach' = 0.2; 'warhead_kg' = 50.0 }
    'torpedo' = @{ 'range_km' = 5.0; 'intercept_pct' = 5.0; 'ammo' = 1.0; 'speed_mach' = 0.05; 'warhead_kg' = 50.0 }
    'asroc' = @{ 'range_km' = 5.0; 'intercept_pct' = 5.0; 'ammo' = 1.0; 'speed_mach' = 0.5; 'warhead_kg' = 10.0 }
    'radar' = @{ 'range_aa_km' = 10.0; 'range_as_km' = 10.0 }
}

$rows = @()
foreach ($f in (Get-ChildItem -Path $DataDir -Filter 'wiki_*.csv' -File)) {
    try {
        $csv = @(Import-Csv -Path $f.FullName -Encoding UTF8)
        Write-Host ("{0}: {1} rows" -f $f.Name, $csv.Count)
        foreach ($r in $csv) { $rows += $r }
    } catch {
        Write-Host ("{0}: parse failed - {1}" -f $f.Name, $_.Exception.Message)
    }
}
if ($rows.Count -eq 0) { throw 'no wiki csv rows found' }

$out = New-Object System.Collections.Generic.List[string]
$out.Add('# =====================================================================')
$out.Add('#  wiki defaults - aggregated from Baidu Baike (wapbaike) by NavalSuite')
$out.Add('#  Each value is the MODE (most frequent bin) of all sampled models.')
$out.Add('#  Format: <category>.<field> = <value>   # n=samples mode-count/total')
$out.Add('#  Edit freely; nothing here is applied unless global.wikiAutoFill = 1')
$out.Add('# =====================================================================')
$out.Add('')

$grouped = $rows | Group-Object { ([string]$_.category).Trim().ToLowerInvariant() }
foreach ($g in ($grouped | Sort-Object Name)) {
    $cat = $g.Name
    if ([string]::IsNullOrWhiteSpace($cat)) { continue }
    $out.Add("[category.$cat]  # models: " + $g.Count)
    $cols = $null
    if ($spec.ContainsKey($cat)) { $cols = $spec[$cat] }
    if ($null -ne $cols) {
        foreach ($col in ($cols.Keys | Sort-Object)) {
            $vals = @()
            foreach ($r in $g.Group) {
                $n = Get-Num $r $col
                if ($null -ne $n -and $n -gt 0) { $vals += $n }
            }
            $m = Get-Mode -Values $vals -Bin $cols[$col]
            if ($null -eq $m) {
                $out.Add(("#  {0}.{1} = (no data)" -f $cat, $col))
            } else {
                $v = [double]$m.Value
                if ([math]::Abs($v - [math]::Round($v)) -lt 0.001) { $s = ([int][math]::Round($v)).ToString() } else { $s = $v.ToString('0.##') }
                $out.Add(("#  {0}.{1} = {2}   # n={3} mode={4}/{5}" -f $cat, $col, $s, $vals.Count, $m.Count, $m.Total))
            }
        }
    }
    $names = ($g.Group | ForEach-Object { [string]$_.model }) -join ', '
    $out.Add('#  models: ' + $names)
    $out.Add('')
}

$outFile = Join-Path $OutDir '_wiki_defaults.txt'
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }
$utf8 = New-Object System.Text.UTF8Encoding($true)
[System.IO.File]::WriteAllText($outFile, (($out -join "`r`n") + "`r`n"), $utf8)
Write-Host "written: $outFile"
if (-not $Quiet) { $out | ForEach-Object { Write-Host $_ } }
