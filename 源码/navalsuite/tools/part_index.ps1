# Join parts.csv (id -> name) with partdump.csv (id -> components) and the wiki CSVs
# (model -> real world numbers), then write a per-part index that the editor shows
# in a read-only column.  ASCII-only script body on purpose (PS 5.1 + GBK).
#
# 2024 rev: model name is taken from the WHOLE [...] block of the part name,
# e.g. "\u7f8e\u56fd[RGM-84 \u201c\u9c7c\u53c9\u201d\u53cd\u8230\u5bfc\u5f39]\u5bfc\u5f39\u53d1\u5c04\u5668" -> "RGM-84 \u201c\u9c7c\u53c9\u201d\u53cd\u8230\u5bfc\u5f39".
# Missile launchers are split into asm / sam by the missile warhead type read from
# _part_defaults.txt (AA -> sam, HE/AP/SemiAp -> asm), falling back to the model text.
param(
    [string] $PartsCsv  = '<旧项目根>\NavalArt_Data\Localization\parts.csv',
    [string] $DumpCsv   = '<旧项目根>\BepInEx\plugins\partdump.csv',
    [string] $DataDir   = '',
    [string] $OutDir    = '<旧项目根>\BepInEx\config\NavalSuite',
    [switch] $Quiet
)

Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
if ([string]::IsNullOrWhiteSpace($DataDir)) { $DataDir = Join-Path $root 'data' }

foreach ($f in @($PartsCsv, $DumpCsv)) {
    if (-not (Test-Path $f)) { throw "missing input: $f" }
}

# ---------- 1. id -> names ----------
$names = @{}
foreach ($row in (Import-Csv -Path $PartsCsv -Header 'raw', 'zh', 'en' -Encoding UTF8)) {
    if ($row.raw -notmatch '^n(\d+)$') { continue }
    $id = [int]$Matches[1]
    $names[$id] = [pscustomobject]@{ Zh = [string]$row.zh; En = [string]$row.en }
}

# ---------- 2. id -> components ----------
$kinds = @{}
foreach ($row in (Import-Csv -Path $DumpCsv -Encoding UTF8)) {
    $id = 0
    if (-not [int]::TryParse([string]$row.id, [ref]$id)) { continue }
    $kinds[$id] = [string]$row.components
}

# ---------- 2b. id -> warhead type (from the plugin dump, may be empty) ----------
$warheads = @{}
$defaultsFile = Join-Path $OutDir '_part_defaults.txt'
if (Test-Path $defaultsFile) {
    foreach ($l in [IO.File]::ReadAllLines($defaultsFile)) {
        $t = $l.Trim()
        if (-not $t.StartsWith('part.')) { continue }
        if ($t -notmatch '^part\.([^.]+)\.warheadType\s*=\s*(.+)$') { continue }
        $warheads[$Matches[1]] = $Matches[2].Trim()
    }
}

function Get-ModelName([string] $zh, [string] $en) {
    # the whole [...] block (or 【】 / () block) is the model name
    foreach ($s in @($zh, $en)) {
        if ([string]::IsNullOrEmpty($s)) { continue }
        foreach ($pair in @(@('[', ']'), @([char]0x3010, [char]0x3011), @([char]0xFF08, [char]0xFF09), @('(', ')'))) {
            $openTag = [string]$pair[0]
            $closeTag = [string]$pair[1]
            $a = $s.IndexOf($openTag)
            $b = $s.LastIndexOf($closeTag)
            if ($a -ge 0 -and $b -gt $a + 1) {
                return $s.Substring($a + 1, $b - $a - 1).Trim()
            }
        }
    }
    return ''
}

function Test-IsSamName([string] $model, [string] $zh) {
    $s = ($model + ' ' + $zh)
    # fangkong / jiankong / haimaque / biaozhun  (regex escapes keep this file ASCII)
    if ($s -match '\u9632\u7A7A|\u8230\u7A7A|\u6D77\u96C0|\u6807\u51C6') { return $true }
    if ($s -match '(?i)ESSM|HHQ|HQ-?\d|SM-?\d|RIM|Aster|CAMM|Sea\s*Sparrow') { return $true }
    return $false
}

function Get-Category([string] $components, [int] $id, [string] $model, [string] $zh) {
    if ($components -match 'Weapon_ASMLauncher') {
        $w = ''
        if ($warheads.ContainsKey([string]$id)) { $w = [string]$warheads[[string]$id] }
        if ($w -ne '') {
            # warhead AA = anti air; HE / AP / SemiAp = anti ship
            if ($w -eq 'AA') { return 'sam' }
            return 'asm'
        }
        # no dump yet -> fall back to the model text
        if (Test-IsSamName $model $zh) { return 'sam' }
        return 'asm'
    }
    if ($components -match 'Weapon_AntiAirGun')   { return 'ciws' }
    if ($components -match 'Part_RangeFinder')     { return 'radar' }
    if ($components -match 'Weapon_Turrent')       { return 'gun' }
    if ($components -match 'Weapon_Torpedo')       { return 'torpedo' }
    if ($components -match 'DepthChargeLauncher')  { return 'depth' }
    if ($components -match '\bProbe\b')            { return 'radar' }
    return $null
}

function Test-CatPair([string] $p, [string] $w) {
    if ($p -eq $w) { return $true }
    if ($p -eq 'asm' -or $p -eq 'sam') { return ($w -in @('asm', 'sam', 'lacm', 'asroc')) }
    if ($p -eq 'ciws')     { return $w -eq 'aa' }
    if ($p -eq 'gun')      { return $w -eq 'ciws' }
    if ($p -eq 'depth')    { return ($w -in @('asroc', 'depth', 'torpedo')) }
    return $false
}

# ---------- 3. wiki models ----------
$wiki = @()
foreach ($f in (Get-ChildItem -Path $DataDir -Filter 'wiki_*.csv' -File)) {
    foreach ($r in (Import-Csv -Path $f.FullName -Encoding UTF8)) {
        $m = [string]$r.model
        if ([string]::IsNullOrWhiteSpace($m)) { continue }
        $cat = [string]$r.category
        if ([string]::IsNullOrWhiteSpace($cat)) { $cat = 'radar' }
        $wiki += [pscustomobject]@{ Model = $m; Cat = $cat.Trim().ToLowerInvariant(); Row = $r }
    }
}

function Get-Tokens([string] $s) {
    # alnum model designators: AK-130, MK-15, AN/SPY-1, H/PJ-38 ...
    $out = New-Object System.Collections.Generic.List[string]
    if ([string]::IsNullOrWhiteSpace($s)) { return $out }
    foreach ($m in [regex]::Matches($s, '[A-Za-z]{1,4}[\s/\-]?\d{1,4}[A-Za-z]?')) {
        $t = ($m.Value -replace '[\s/\-]', '').ToUpperInvariant()
        if ($t.Length -ge 3) { $out.Add($t) }
    }
    return $out
}

function Get-Bigrams([string] $s) {
    $clean = ($s -replace '[^\u4e00-\u9fa5]', '')
    $out = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt $clean.Length - 1; $i++) { $out.Add($clean.Substring($i, 2)) }
    return $out
}

function Get-Score($part, $w) {
    $score = 0
    $pTokens = @(Get-Tokens $part.En) + @(Get-Tokens $part.Zh)
    $wTokens = @(Get-Tokens $w.Model)
    foreach ($pt in $pTokens) {
        foreach ($wt in $wTokens) {
            if ($pt -eq $wt) { $score += 6 }
            elseif ($wt.Contains($pt) -or $pt.Contains($wt)) { $score += 3 }
        }
    }
    $pb = Get-Bigrams $part.Zh
    $wb = Get-Bigrams $w.Model
    $hit = 0
    foreach ($g in $pb) { if ($wb -contains $g) { $hit++ } }
    if ($hit -ge 3) { $score += [math]::Min(10, $hit + 2) }
    if ($part.Zh.Length -ge 2 -and $w.Model.Contains($part.Zh)) { $score += 5 }
    foreach ($g in $pb) {
        if ($g.Length -eq 2 -and $w.Model.Contains($g)) { $score += 1 }
    }
    return $score
}

# ---------- 4. build index ----------
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('# =====================================================================')
$lines.Add('#  _part_index.txt - vanilla part id -> name -> wiki model match')
$lines.Add('#  generated by navalsuite\tools\part_index.ps1')
$lines.Add('#  format: #  <id> = <zh> | <en> | <category> | <match info> | <model> | <warhead>')
$lines.Add('#  model    : the whole [...] block of the part name')
$lines.Add('#  warhead  : AA / HE / AP / SemiAp (missile launchers only, from _part_defaults.txt)')
$lines.Add('#  "(no wiki data)" means: no Baike/Wiki row matched this part by name.')
$lines.Add('# =====================================================================')
$lines.Add('')

$matched = 0; $unmatched = 0; $noCat = 0; $samCount = 0
$valueLines = New-Object System.Collections.Generic.List[string]
$rowsOut = @()
foreach ($id in ($names.Keys | Sort-Object)) {
    $nm = $names[$id]
    $comps = $kinds[$id]
    $model = Get-ModelName $nm.Zh $nm.En
    $cat = $null
    if ($null -ne $comps) { $cat = Get-Category $comps $id $model $nm.Zh }
    if ($null -eq $cat) {
        $noCat++
        # also write a line, only the name (the editor tree uses it to show what a part is)
        $lines.Add(("#  {0} = {1} | {2} | (other) |" -f $id, $nm.Zh, $nm.En))
        continue
    }
    $war = ''
    if ($warheads.ContainsKey([string]$id)) { $war = [string]$warheads[[string]$id] }
    if ($cat -eq 'sam') { $samCount++ }

    # subject used for name matching: the model inside [] when we have one
    $subj = if ($model.Length -gt 0) { [pscustomobject]@{ Zh = $model; En = [string]$nm.En } } else { $nm }

    # caliber (mm) of the part, used to veto "76mm part matched to a 130mm model"
    $calPart = 0
    foreach ($src in @($nm.Zh, $nm.En)) {
        if ($src -match '(\d{2,3})\s*(?:mm|MM|\u6beb\u7c73)') { $calPart = [int]$Matches[1]; break }
    }

    $best = $null; $bestScore = 0
    foreach ($w in $wiki) {
        if (-not (Test-CatPair $cat $w.Cat)) { continue }
        $calW = 0
        foreach ($src in @([string]$w.Row.caliber_mm, $w.Model)) {
            if ($src -match '(\d{2,3})\s*(?:mm|MM|\u6beb\u7c73)') { $calW = [int]$Matches[1]; break }
        }
        if ($calPart -gt 0 -and $calW -gt 0 -and $calW -ne $calPart) { continue }
        $s = Get-Score $subj $w
        if ($s -gt $bestScore) { $bestScore = $s; $best = $w }
    }

    $prefix = ''
    if (-not ($best -and $bestScore -ge 5)) {
        # fall back: same category + same caliber, marked as "reference by caliber"
        $cal = $null
        foreach ($src in @($nm.Zh, $nm.En)) {
            if ($src -match '(\d{2,3})\s*(?:mm|MM|\u6beb\u7c73)') { $cal = [int]$Matches[1]; break }
        }
        $best = $null; $bestScore = 0
        if ($null -ne $cal) {
            foreach ($w in $wiki) {
                if (-not (Test-CatPair $cat $w.Cat)) { continue }
                $wc = 0
                foreach ($src in @([string]$w.Row.caliber_mm, $w.Model)) {
                    if ($src -match '(\d{2,3})\s*(?:mm|MM|\u6beb\u7c73)') { $wc = [int]$Matches[1]; break }
                }
                if ($wc -ne $cal) { continue }
                $hasRange = -not [string]::IsNullOrWhiteSpace([string]$w.Row.range_km)
                $score = if ($hasRange) { 3 } else { 1 }
                if ($score -gt $bestScore) { $bestScore = $score; $best = $w }
            }
            if ($best) { $prefix = '[by caliber ' + $cal + 'mm] ' }
        }
    }

    $tail = ''
    if ($model.Length -gt 0) { $tail += ' | model: ' + $model }
    if ($war.Length -gt 0) { $tail += ' | warhead: ' + $war }

    if ($best) {
        $r = $best.Row
        $vals = New-Object System.Collections.Generic.List[string]
        foreach ($p in $r.PSObject.Properties) {
            if ($p.Name -in @('model', 'category', 'role', 'band', 'source')) { continue }
            if ([string]::IsNullOrWhiteSpace([string]$p.Value)) { continue }
            $vals.Add($p.Name + '=' + [string]$p.Value)
        }
        $extra = ''
        if ($vals.Count -gt 0) { $extra = ' [' + ($vals -join ', ') + ']' }
        $shown = $prefix + $best.Model
        $lines.Add(("#  {0} = {1} | {2} | {3} | {4}{5}{6}" -f $id, $nm.Zh, $nm.En, $cat, $shown, $extra, $tail))
        $rowsOut += [pscustomobject]@{ Id = $id; Zh = $nm.Zh; En = $nm.En; Cat = $cat; Model = $model; Warhead = $war; Wiki = $shown; Values = ($vals -join '; ') }
        if ($prefix) { $valueLines.Add(("part.{0}.__ref = 1" -f $id)) }
        foreach ($v in $vals) {
            $eq = $v.IndexOf('=')
            if ($eq -le 0) { continue }
            $valueLines.Add(("part.{0}.{1} = {2}" -f $id, $v.Substring(0, $eq), $v.Substring($eq + 1)))
        }
        $matched++
    } else {
        $lines.Add(("#  {0} = {1} | {2} | {3} | (no wiki data){4}" -f $id, $nm.Zh, $nm.En, $cat, $tail))
        $rowsOut += [pscustomobject]@{ Id = $id; Zh = $nm.Zh; En = $nm.En; Cat = $cat; Model = $model; Warhead = $war; Wiki = '(no wiki data)'; Values = '' }
        $unmatched++
    }
}

$outFile = Join-Path $OutDir '_part_index.txt'
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }
$utf8 = New-Object System.Text.UTF8Encoding($true)
[System.IO.File]::WriteAllText($outFile, (($lines -join "`r`n") + "`r`n"), $utf8)

$valFile = Join-Path $OutDir '_part_values.txt'
$valHeader = @(
    '# ======================================================================'
    '# per-part wiki values (id comes from the numeric prefix of the part name)'
    '#   part.<id>.<field> = value      value of that model on the wiki'
    '#   part.<id>.__ref  = 1           the row came from "same caliber" reference'
    '# the plugin reads this file for "fill defaults by model"; an explicit table row wins.'
    '# generated by navalsuite\tools\part_index.ps1 - do not edit by hand.'
    '# ======================================================================'
)
[System.IO.File]::WriteAllText($valFile, ((($valHeader + $valueLines) -join "`r`n") + "`r`n"), $utf8)

$csvOut = Join-Path $DataDir 'part_index.csv'
if (-not (Test-Path $DataDir)) { New-Item -ItemType Directory -Path $DataDir -Force | Out-Null }
if ($rowsOut.Count -gt 0) {
    $rowsOut | Export-Csv -Path $csvOut -NoTypeInformation -Encoding UTF8
}

Write-Host ("parts.csv: {0} names, partdump: {1} parts, wiki models: {2}, warheads known: {3}" -f $names.Count, $kinds.Count, $wiki.Count, $warheads.Count)
Write-Host ("weapon/radar parts: {0}  matched: {1}  unmatched: {2}  (non-weapon skipped: {3})" -f ($matched + $unmatched), $matched, $unmatched, $noCat)
Write-Host ("launchers: {0}  of which sam(AA): {1}" -f ($rowsOut | Where-Object { $_.Cat -in @('asm', 'sam') }).Count, $samCount)
Write-Host "written: $outFile"
Write-Host "written: $csvOut"
if (-not $Quiet) {
    $rowsOut | Group-Object Cat | Sort-Object Name | ForEach-Object {
        $m = @($_.Group | Where-Object { $_.Wiki -ne '(no wiki data)' }).Count
        Write-Host ("  {0,-8} parts={1,-4} matched={2}" -f $_.Name, $_.Count, $m)
    }
}
