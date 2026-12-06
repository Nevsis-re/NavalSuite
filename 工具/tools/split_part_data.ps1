# ============================================================
#  区分原版零件数据 / MOD 零件数据，并导出「只含原版」的配置副本
#  ------------------------------------------------------------
#  用 _part_defaults.txt 里导出的零件 ID 判定：
#    0..1578        -> 原版（游戏自带）
#    2992..3004     -> 插件生成（倒角模具 / 补给件 / 配置表克隆件）
#    其它            -> MOD 零件（不随测试包发布）
#  输出：
#    data\part_data\原版\   _part_defaults / _part_index / _part_values / part_index.csv
#    data\part_data\模组\   同上，只含 MOD 零件
#    data\part_data\插件生成\ 只含 2992..3004
#    data\part_data\report.txt 数量统计 + MOD 零件 ID 清单
#    dist\_vanilla-config\NavalSuite\  去掉 MOD 行后的配置副本（打包用）
#  用法：powershell -NoProfile -ExecutionPolicy Bypass -File split_part_data.ps1
# ============================================================
param(
    [string]$ConfigDir = '',
    [string]$DataDir   = '',
    [string]$DistDir   = ''
)

$ErrorActionPreference = 'Stop'
$proj = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$own = Split-Path $PSScriptRoot -Parent
$inGame = Test-Path (Join-Path $own 'NavalArt.exe')
if (-not $ConfigDir) {
    if ($inGame) { $ConfigDir = Join-Path $own 'BepInEx\config\NavalSuite' }
    elseif ($env:NAVALART_DIR) { $ConfigDir = Join-Path $env:NAVALART_DIR 'BepInEx\config\NavalSuite' }
    else { throw '请用 -ConfigDir 指定配置表目录（<游戏目录>\BepInEx\config\NavalSuite），或设置环境变量 NAVALART_DIR' }
}
if (-not $DataDir) { if ($inGame) { $DataDir = Join-Path $own 'data\part_data' } else { $DataDir = Join-Path $proj '数据' } }
if (-not $DistDir) { if ($inGame) { $DistDir = Join-Path $own '_vanilla-config\NavalSuite' } else { $DistDir = Join-Path $proj '发行\dist\_vanilla-config\NavalSuite' } }
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Read-Text($p) {
    if (-not (Test-Path $p)) { return $null }
    return [IO.File]::ReadAllText($p, [Text.Encoding]::UTF8)
}
function Write-Text($p, $text) {
    $dir = Split-Path -Parent $p
    if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    [IO.File]::WriteAllText($p, $text, $utf8)
}

function Get-IdClass([int]$id) {
    if ($id -ge 0 -and $id -le 1578) { return 'vanilla' }
    if ($id -ge 2992 -and $id -le 3004) { return 'plugin' }
    return 'mod'
}

# ---------- 1. 原版 ID 集合（来自 _part_defaults.txt） ----------
$defaultsPath = Join-Path $ConfigDir '_part_defaults.txt'
$defaultsText = Read-Text $defaultsPath
if (-not $defaultsText) { throw "找不到 $defaultsPath" }
$allIds = [regex]::Matches($defaultsText, '(?m)^part\.(\d+)\.') | ForEach-Object { [int]$_.Groups[1].Value } | Sort-Object -Unique
$vanillaIds = @($allIds | Where-Object { (Get-IdClass $_) -eq 'vanilla' })
$pluginIds  = @($allIds | Where-Object { (Get-IdClass $_) -eq 'plugin' })
$vanillaLookup = @{}
foreach ($i in $vanillaIds) { $vanillaLookup[$i] = 1 }

# ---------- 2. 逐文件切分 ----------
$targets = @{
    '_part_defaults.txt' = @{ Kind = 'kv';     Pattern = '(?m)^part\.(\d+)\.' }
    '_part_index.txt'    = @{ Kind = 'index';  Pattern = '(?m)^#\s+(\d+)\s*=' }
    '_part_values.txt'   = @{ Kind = 'kv';     Pattern = '(?m)^part\.(\d+)\.' }
    'part_index.csv'     = @{ Kind = 'csv';    Pattern = '(?m)^"(\d+)"' }
}

$counts = @{}
foreach ($name in $targets.Keys) {
    $path = if ($name -eq 'part_index.csv') { Join-Path $DataDir $name } else { Join-Path $ConfigDir $name }
    $text = Read-Text $path
    if (-not $text) { Write-Host "[跳过] $name 不存在"; continue }

    $buckets = @{ vanilla = New-Object System.Collections.Generic.List[string]; mod = New-Object System.Collections.Generic.List[string]; plugin = New-Object System.Collections.Generic.List[string] }
    $header = New-Object System.Collections.Generic.List[string]

    if ($targets[$name].Kind -eq 'csv') {
        $lines = $text -split "`r?`n"
        $header.Add($lines[0])
        for ($i = 1; $i -lt $lines.Length; $i++) {
            $line = $lines[$i]
            if ($line -notmatch $targets[$name].Pattern) { $header.Add($line); continue }
            $id = [int]$Matches[1]
            $buckets[(Get-IdClass $id)].Add($line)
        }
    }
    else {
        $lines = $text -split "`r?`n"
        foreach ($line in $lines) {
            if ($line -match $targets[$name].Pattern) {
                $id = [int]$Matches[1]
                $buckets[(Get-IdClass $id)].Add($line)
            }
            else { $header.Add($line) }
        }
    }

    $head = ($header -join "`r`n")
    foreach ($bucket in @('vanilla','mod','plugin')) {
        $folder = switch ($bucket) { 'vanilla' { '原版' } 'mod' { '模组' } 'plugin' { '插件生成' } }
        $body = ($buckets[$bucket] -join "`r`n")
        $out = if ($body.Length -gt 0) { $head + "`r`n" + $body + "`r`n" } else { $head + "`r`n" }
        Write-Text (Join-Path $DataDir "part_data\$folder\$name") $out
    }
    $counts[$name] = @{
        vanilla = ($buckets['vanilla'] | Where-Object { $_ -match $targets[$name].Pattern }).Count
        mod     = ($buckets['mod'] | Where-Object { $_ -match $targets[$name].Pattern }).Count
        plugin  = ($buckets['plugin'] | Where-Object { $_ -match $targets[$name].Pattern }).Count
    }
    Write-Host ("[切分] {0}: 原版 {1} / 模组 {2} / 插件 {3}" -f $name, $counts[$name]['vanilla'], $counts[$name]['mod'], $counts[$name]['plugin'])
}

# ---------- 3. MOD 零件 ID 清单 ----------
$nameMap = @{}
$csvPath = Join-Path $DataDir 'part_index.csv'
$csvText = Read-Text $csvPath
if ($csvText) {
    foreach ($line in ($csvText -split "`r?`n")) {
        if ($line -match '^"(\d+)","([^"]*)"') {
            $nameMap[[int]$Matches[1]] = $Matches[2]
        }
    }
}
$modIds = New-Object System.Collections.Generic.SortedSet[int]
# 1) 配置表里出现的模组 ID（武器/雷达/零件等覆盖行）
$configFilesForIds = Get-ChildItem $ConfigDir -File -Filter '*.txt' | Where-Object { $_.Name -notlike '_*' -and $_.Name -notlike '*.bak*' }
foreach ($file in $configFilesForIds) {
    foreach ($line in [IO.File]::ReadAllLines($file.FullName, [Text.Encoding]::UTF8)) {
        if ($line -match '^\s*([0-9]{1,10})\s*[\.=]') {
            $id = [int]$Matches[1]
            if ((Get-IdClass $id) -eq 'mod') { [void]$modIds.Add($id) }
        }
    }
}
# 2) 武器/模块导出清单里「来源 != 原版」的零件
$wpCsv = Join-Path $DataDir 'weapon_module_parts.csv'
if (Test-Path $wpCsv) {
    foreach ($row in (Import-Csv $wpCsv -Encoding UTF8)) {
        if ($row.来源 -and $row.来源 -ne '原版') {
            $n = 0
            if ([int]::TryParse($row.ID, [ref]$n) -and (Get-IdClass $n) -eq 'mod') { [void]$modIds.Add($n) }
        }
    }
}
$modText = @()
$modText += '# MOD 零件 ID（不随测试包发布）'
$modText += '# 来源：配置表目录里的零件数据 + 武器/模块导出清单'
$modText += ''
foreach ($i in $modIds) {
    $n = if ($nameMap.ContainsKey($i)) { $nameMap[$i] } else { '' }
    $modText += ("{0}`t{1}" -f $i, $n)
}
Write-Text (Join-Path $DataDir 'part_data\mod_part_ids.txt') ($modText -join "`r`n")

$report = @()
$report += '零件数据区分报告'
$report += ('生成时间: ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
$report += ('配置目录: ' + $ConfigDir)
$report += ''
$report += ("原版零件 ID: {0} 个（0..1578）" -f $vanillaIds.Count)
$report += ("插件生成 ID: {0} 个（{1}）" -f $pluginIds.Count, ($pluginIds -join ','))
$report += ("MOD 零件 ID: {0} 个" -f $modIds.Count)
$report += ''
foreach ($k in $counts.Keys) {
    $report += ("{0}: 原版 {1} 行 / 模组 {2} 行 / 插件 {3} 行" -f $k, $counts[$k]['vanilla'], $counts[$k]['mod'], $counts[$k]['plugin'])
}
Write-Text (Join-Path $DataDir 'part_data\report.txt') ($report -join "`r`n")
Write-Host "报告: $(Join-Path $DataDir 'part_data\report.txt')"

# ---------- 4. 导出只含原版的配置副本（打包用） ----------
if (-not (Test-Path $DistDir)) { New-Item -ItemType Directory -Force -Path $DistDir | Out-Null }
$configFiles = Get-ChildItem $ConfigDir -File -Filter '*.txt' | Where-Object { $_.Name -notlike '_*' -and $_.Name -notlike '*.bak*' }
$dropped = @{}
foreach ($file in $configFiles) {
    $lines = [IO.File]::ReadAllLines($file.FullName, [Text.Encoding]::UTF8)
    $kept = New-Object System.Collections.Generic.List[string]
    $dropCount = 0
    foreach ($line in $lines) {
        if ($line -match '^\s*([0-9]{1,10})\s*[\.=]') {
            $id = [int]$Matches[1]
            if ((Get-IdClass $id) -eq 'mod') { $dropCount++; continue }
        }
        $kept.Add($line)
    }
    [IO.File]::WriteAllText((Join-Path $DistDir $file.Name), (($kept -join "`r`n") + "`r`n"), $utf8)
    if ($dropCount -gt 0) { $dropped[$file.Name] = $dropCount }
}
# tools.txt 记录的是「本机装了哪些外部工具」，属于机器相关数据，发行副本里一律写成中性模板
$toolsTxt = Join-Path $DistDir 'tools.txt'
if (Test-Path $toolsTxt) {
    $neutralTools = @"
# 外部工具路径（全部可留空）
# 本文件是随包的中性模板：不包含任何开发者本机路径。
# 需要哪个就填哪个，留空则对应按钮自动隐藏。
# blender.path 填了以后，白模导出可以选「导出并在 Blender 打开」。

vs.path =
vscode.path =
dsh.path =
copilot.path =
github.path = https://github.com
git.path =
dnspy.path =
blender.path =
editor.path =
modelExportDir =
"@
    [IO.File]::WriteAllText($toolsTxt, $neutralTools, (New-Object Text.UTF8Encoding($false)))
}

Write-Host ('[配置] 已导出原版配置副本 -> ' + $DistDir)
if ($dropped.Count -gt 0) {
    foreach ($k in $dropped.Keys) { Write-Host ("         去掉模组行: {0} {1} 行" -f $k, $dropped[$k]) }
}

# ---------- 5. 顺手把原版默认值写进 data\part_data\原版 ----------
Write-Host '完成。'
