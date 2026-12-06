# 导出 MOD 零件数据，并从现有配置表里删除 MOD 内容
#
# 用法（默认只预览，不改文件）：
#   powershell -NoProfile -ExecutionPolicy Bypass -File export_mod_parts.ps1
# 真正执行：
#   powershell -NoProfile -ExecutionPolicy Bypass -File export_mod_parts.ps1 -Apply
#
# 分类规则与 split_part_data.ps1 一致：
#   ID 0..1578       原版
#   ID 2992..3004    插件生成（倒角模具 / 克隆件 / 补给件）
#   其余数字 ID      模组零件
#
# 导出位置：<OutDir>\<原文件名>.mod.txt（保留原来的表头注释 + 被拆出的行）
#           <OutDir>\mod_part_ids.txt（模组零件 ID + 名称）
#           <OutDir>\report.txt
#           <OutDir>\backup_<时间>\（-Apply 时先整目录备份）
param(
    [string]$ConfigDir = '',
    [string]$OutDir = '',
    [string]$Csv = '',
    [int]$VanillaMax = 1578,
    [int]$PluginMin = 2992,
    [int]$PluginMax = 3004,
    [switch]$Apply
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
if (-not $OutDir) { if ($inGame) { $OutDir = Join-Path $own 'data\mod_parts' } else { $OutDir = Join-Path $proj '数据\mod_parts' } }
if (-not $Csv) { $Csv = if ($inGame) { '' } else { Join-Path $proj '数据\weapon_module_parts.csv' } }
function Say($m) { Write-Host $m }

function Get-IdClass([string]$id) {
    $n = 0
    if (-not [int]::TryParse($id, [ref]$n)) { return 'other' }
    if ($n -lt 0) { return 'other' }
    if ($n -le $VanillaMax) { return 'vanilla' }
    if ($n -ge $PluginMin -and $n -le $PluginMax) { return 'plugin' }
    return 'mod'
}

function Get-LineId([string]$line) {
    # part.<id>.<field> = v   /   <id>.<field> = v   /   #  <id> = name...
    $m = [regex]::Match($line, '^\s*(?:#\s*)?(?:part\.)?(\d{1,10})\s*[\.=]')
    if ($m.Success) { return $m.Groups[1].Value }
    return $null
}

if (-not (Test-Path -LiteralPath $ConfigDir)) { throw "配置目录不存在: $ConfigDir" }
if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Force -Path $OutDir | Out-Null }

# ---------- 1) 收集模组零件 ID ----------
$modIds = New-Object 'System.Collections.Generic.HashSet[string]'
$nameById = @{}

if (Test-Path -LiteralPath $Csv) {
    try {
        $rows = Import-Csv -LiteralPath $Csv -Encoding UTF8
        $cols = $rows | Select-Object -First 1
        $srcCol = ($cols.PSObject.Properties.Name | Where-Object { $_ -eq '来源' } | Select-Object -First 1)
        if (-not $srcCol) { $srcCol = ($cols.PSObject.Properties.Name | Where-Object { $_ -match '来源|Source|source' } | Select-Object -First 1) }
        $idCol = ($cols.PSObject.Properties.Name | Where-Object { $_ -eq 'ID' } | Select-Object -First 1)
        if (-not $idCol) { $idCol = ($cols.PSObject.Properties.Name | Select-Object -First 1) }
        $nameCol = ($cols.PSObject.Properties.Name | Where-Object { $_ -match '名|Name|name' } | Select-Object -First 1)
        Say ("CSV: " + $rows.Count + " 行，ID 列=" + $idCol + " 来源列=" + $srcCol)
        foreach ($r in $rows) {
            $id = [string]$r.$idCol
            if ($id -notmatch '^\d+$') { continue }
            $src = if ($srcCol) { [string]$r.$srcCol } else { '' }
            if ($src -eq '原版') { continue }
            if ((Get-IdClass $id) -eq 'mod') {
                [void]$modIds.Add($id)
                if ($nameCol -and -not $nameById.ContainsKey($id)) { $nameById[$id] = [string]$r.$nameCol }
            }
        }
    } catch { Say ("警告: 读取 CSV 失败: " + $_.Exception.Message) }
}

# 配置表里出现的数字 ID 也纳入判定（CSV 可能过期/缺失）
$files = Get-ChildItem -LiteralPath $ConfigDir -Filter *.txt |
    Where-Object { $_.Name -notmatch '\.bak|\.old|^_mod_part_defaults' }
foreach ($f in $files) {
    foreach ($line in [IO.File]::ReadAllLines($f.FullName)) {
        $id = Get-LineId $line
        if (-not $id) { continue }
        if ((Get-IdClass $id) -eq 'mod') { [void]$modIds.Add($id) }
    }
}
Say ("模组零件 ID: " + $modIds.Count + " 个")

# ---------- 2) 预览 / 拆分 ----------
$stamp = (Get-Date).ToString('yyyyMMdd_HHmmss')
$backupDir = Join-Path $OutDir ('backup_' + $stamp)
$plan = @()
$totalMod = 0
foreach ($f in $files) {
    $bytes = [IO.File]::ReadAllBytes($f.FullName)
    $hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
    $lines = [IO.File]::ReadAllLines($f.FullName)
    $modLines = New-Object System.Collections.Generic.List[string]
    $keepLines = New-Object System.Collections.Generic.List[string]
    foreach ($line in $lines) {
        $id = Get-LineId $line
        if ($id -and $modIds.Contains($id) -and -not $line.TrimStart().StartsWith("#")) { $modLines.Add($line) }
        else { $keepLines.Add($line) }
    }
    if ($modLines.Count -eq 0) { continue }
    $totalMod += $modLines.Count
    $plan += [pscustomobject]@{ File = $f; Keep = $keepLines; Mod = $modLines; HasBom = $hasBom; ModCount = $modLines.Count }
}

if ($plan.Count -eq 0) {
    Say '现有配置里没有模组零件内容，无需清理。'
    return
}

Say ''
Say ('将导出/删除的模组行（共 ' + $totalMod + ' 行）:')
$plan | Sort-Object ModCount -Descending | ForEach-Object {
    Say ('  ' + $_.File.Name.PadRight(24) + ' 模组行 ' + $_.ModCount + ' / 总行 ' + ($_.Keep.Count + $_.Mod.Count))
}

# 导出 MOD 文件
foreach ($p in $plan) {
    $target = Join-Path $OutDir ($p.File.Name + '.mod.txt')
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('# ==== 从 ' + $p.File.Name + ' 拆出的模组零件行（' + $p.ModCount + ' 行） ====')
    [void]$sb.AppendLine('# 说明：这些是 MOD 零件的配置覆盖，已从现用配置表删除，仅保留在此备查/回迁。')
    foreach ($l in $p.Mod) { [void]$sb.AppendLine($l) }
    [IO.File]::WriteAllText($target, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
}
Say ''
Say ('已导出模组内容 → ' + $OutDir)

# ID 清单
$idSb = New-Object System.Text.StringBuilder
[void]$idSb.AppendLine('# 模组零件 ID（与 split_part_data.ps1 规则一致：0-' + $VanillaMax + ' 原版，' + $PluginMin + '-' + $PluginMax + ' 插件生成，其余为模组）')
[void]$idSb.AppendLine('# 生成时间: ' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'))
foreach ($id in ($modIds | Sort-Object { [int]$_ })) {
    $nm = if ($nameById.ContainsKey($id)) { $nameById[$id] } else { '' }
    [void]$idSb.AppendLine(('part.' + $id + ' = ' + $nm))
}
[IO.File]::WriteAllText((Join-Path $OutDir 'mod_part_ids.txt'), $idSb.ToString(), (New-Object System.Text.UTF8Encoding($false)))

$report = New-Object System.Text.StringBuilder
[void]$report.AppendLine('# MOD 零件导出/清理报告')
[void]$report.AppendLine('配置目录: ' + $ConfigDir)
[void]$report.AppendLine('导出目录: ' + $OutDir)
[void]$report.AppendLine('时间: ' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'))
[void]$report.AppendLine('模组零件 ID: ' + $modIds.Count + ' 个')
[void]$report.AppendLine('删除行数: ' + $totalMod)
foreach ($p in $plan) { [void]$report.AppendLine('  ' + $p.File.Name + ': ' + $p.ModCount) }
[void]$report.AppendLine('备份: ' + $backupDir)
[IO.File]::WriteAllText((Join-Path $OutDir 'report.txt'), $report.ToString(), (New-Object System.Text.UTF8Encoding($false)))

if (-not $Apply) {
    Say ''
    Say '预览模式：没有改动任何配置。加 -Apply 才会真的删除。'
    return
}

# ---------- 3) 备份并删除 ----------
New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
foreach ($f in $files) { Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $backupDir $f.Name) -Force }
Say ('已备份原配置 → ' + $backupDir)

foreach ($p in $plan) {
    $enc = New-Object System.Text.UTF8Encoding($p.HasBom)
    [IO.File]::WriteAllLines($p.File.FullName, $p.Keep, $enc)
}
Say ''
Say ('已删除模组内容：' + $plan.Count + ' 个文件 / ' + $totalMod + ' 行')
Say ('如需恢复：把 ' + $backupDir + ' 里的文件复制回 ' + $ConfigDir)
Say '提示：插件启动后会把原版数值写回 _part_defaults.txt，模组数值单独写到 _mod_part_defaults.txt（world.txt 的 global.separateModParts = 0 可合并）。'
