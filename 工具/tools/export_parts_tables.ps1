# ============================================================
#  导出「被插件修改/添加数据的零件」及其对应配置表（只含原版，零 MOD 残留）
#  ------------------------------------------------------------
#  判定规则（与 split_part_data.ps1 一致）：
#    0..1578        -> 原版零件（游戏自带）
#    2992..3000     -> 插件生成零件（2992 倒角模具 / 2993..3000 补给件；3001..3004 历史克隆机已废弃）
#    其它            -> MOD 零件（导出时整行剔除，并记入 配置表\_剔除记录.txt）
#  输出：
#    使用说明.txt
#    零件清单.csv / 零件清单.md       零件 ID / 中英文名 / 类别 / 来源 / 涉及表与字段
#    零件数据明细.txt                 逐零件的「表.字段 = 值」全量明细（已去除 MOD 行）
#    配置表\*.txt                     只保留原版与插件生成行的配置表副本
#    配置表\_剔除记录.txt              每个表剔除了哪些 MOD 行（ID + 名称）
#    校验报告.txt                     数量统计 + 复检结果（导出目录内 MOD 行必须为 0）
#  用法：
#    powershell -NoProfile -ExecutionPolicy Bypass -File export_parts_tables.ps1
# ============================================================
param(
    [string]$ConfigDir = '<游戏目录>\BepInEx\config\NavalSuite',
    [string]$DataDir   = '',
    [string]$OutDir    = ''
)

$ErrorActionPreference = 'Stop'
$proj = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if (-not $DataDir) { $DataDir = Join-Path $proj '数据' }
if (-not $OutDir) { $OutDir = Join-Path $proj '发行\dist\零件与配置导出' }
$utf8Bom = New-Object System.Text.UTF8Encoding($true)

function Read-Text($p) {
    if (-not (Test-Path $p)) { return $null }
    return [IO.File]::ReadAllText($p, [Text.Encoding]::UTF8)
}
function Write-Text($p, $text) {
    $dir = Split-Path -Parent $p
    if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    [IO.File]::WriteAllText($p, $text, $utf8Bom)
}
function Get-IdClass([int]$id) {
    if ($id -ge 0 -and $id -le 1578) { return 'vanilla' }
    if ($id -ge 2992 -and $id -le 3004) { return 'plugin' }
    return 'mod'
}

# ---------- 1. 零件名称与类别 ----------
$names = @{}
$csv = Join-Path $DataDir 'part_index.csv'
if (Test-Path $csv) {
    foreach ($r in (Import-Csv $csv -Encoding UTF8)) {
        $n = 0
        if ([int]::TryParse($r.Id, [ref]$n)) {
            $names[$n] = @{ Zh = $r.Zh; En = $r.En; Cat = $r.Cat }
        }
    }
}
# 补充来源：part_data\原版\_part_index.txt（覆盖 part_index.csv 没有的 ID，如 1241 天线）
$pi = Join-Path $DataDir 'part_data\原版\_part_index.txt'
if (Test-Path $pi) {
    foreach ($line in [IO.File]::ReadAllLines($pi, [Text.Encoding]::UTF8)) {
        if ($line -match '^\#\s+([0-9]{1,10})\s*=\s*(.*)$') {
            $id = [int]$Matches[1]
            if ($names.ContainsKey($id)) { continue }
            $cols = $Matches[2] -split '\s*\|\s*'
            $zh = if ($cols.Count -gt 0) { $cols[0].Trim() } else { '' }
            $en = if ($cols.Count -gt 1) { $cols[1].Trim() } else { '' }
            $ct = if ($cols.Count -gt 2) { $cols[2].Trim().Trim('(', ')') } else { '' }
            if ($zh -or $en) { $names[$id] = @{ Zh = $zh; En = $en; Cat = $ct } }
        }
    }
}
function Part-Name([int]$id) {
    if ($names.ContainsKey($id)) { $v = $names[$id]; if ($v.Zh) { return $v.Zh } else { return $v.En } }
    if ($id -ge 3001 -and $id -le 3004) { return ('配置表克隆件 {0}' -f $id) }
    if ($id -ge 2993 -and $id -le 3000) { return ('补给/维修件 {0}' -f $id) }
    if ($id -eq 2992) { return '倒角模具' }
    return ''
}
function Part-En([int]$id) {
    if ($names.ContainsKey($id)) { return $names[$id].En }
    return ''
}
function Part-Cat([int]$id) {
    if ($names.ContainsKey($id)) { return $names[$id].Cat }
    return ''
}

$catZh = @{
    'gun' = '火炮'; 'torpedo' = '鱼雷'; 'missile' = '导弹'; 'radar' = '雷达';
    'ciws' = '近防'; 'ciws2' = '近防'; 'sam' = '防空导弹'; 'aam' = '空空导弹';
    'aircraft' = '飞机'; 'engine' = '动力'; 'armor' = '装甲'; 'fuel' = '燃料';
    'ammo' = '弹药'; 'turret' = '炮塔'; 'sonar' = '声呐'; 'decoy' = '干扰';
    'missilelauncher' = '导弹发射器'; 'launcher' = '发射器'; 'boat' = '小艇';
    'perk' = '特性'; 'asm' = '反舰导弹'; 'depth' = '反潜深弹'; 'bomb' = '航空炸弹';
    'rocket' = '火箭弹'; 'mine' = '水雷'; 'torpedo_launcher' = '鱼雷发射器'
}
$tableHint = @{
    'radars.txt'   = '雷达'; 'weapons.txt' = '武器'; 'missiles.txt' = '导弹机制';
    'ammo.txt'     = '弹药'; 'loadouts.txt' = '飞机挂载'; 'aircraft.txt' = '飞机';
    'perks.txt'    = '特性'; 'hidden.txt' = '隐藏零件'; 'ai.txt' = 'AI / 僚机'
}

# ---------- 2. 扫描配置表 ----------
$configFiles = Get-ChildItem $ConfigDir -File -Filter '*.txt' |
    Where-Object { $_.Name -notlike '_*' -and $_.Name -notlike 'ui_auto*' -and $_.Name -notlike 'ui_*' } |
    Sort-Object Name

$part = @{}
$dropped = @{}
$keptLines = @{}
$tableStats = @{}
$refs = New-Object System.Collections.Generic.List[string]

foreach ($file in $configFiles) {
    $lines = [IO.File]::ReadAllLines($file.FullName, [Text.Encoding]::UTF8)
    $kept = New-Object System.Collections.Generic.List[string]
    $drop = New-Object System.Collections.Generic.List[string]
    foreach ($line in $lines) {
        if ($line -match '^\s*([0-9]{1,10})\s*[\.=]') {
            $id = [int]$Matches[1]
            if ((Get-IdClass $id) -eq 'mod') {
                $drop.Add($line)
                if (-not $dropped.ContainsKey($file.Name)) { $dropped[$file.Name] = New-Object System.Collections.Generic.List[string] }
                $dropped[$file.Name].Add($line)
                continue
            }
            if (-not $part.ContainsKey($id)) { $part[$id] = @{ Files = @{}; Class = (Get-IdClass $id) } }
            if (-not $part[$id].Files.ContainsKey($file.Name)) {
                $part[$id].Files[$file.Name] = New-Object System.Collections.Generic.List[string]
            }
            $rest = $line.Substring($Matches[0].Length).Trim()
            $field = ($rest -split '\s*=\s*')[0].Trim()
            if ($field) { $part[$id].Files[$file.Name].Add($field) }
        }
        # 值里的 ID 列表（partIds / wingmanPartIds / fireControlRadarIds …）也要清掉 MOD 零件 ID
        elseif ($line -match '^(\s*[A-Za-z0-9_.]*(?:partIds|PartIds|Ids|IDs)\s*=\s*)([0-9,\s]+?)(\s*#.*)?$') {
            $head = $Matches[1]; $vals = $Matches[2]; $tail = $Matches[3]
            $ids = @($vals -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
            $keepIds = New-Object System.Collections.Generic.List[string]
            $removed = New-Object System.Collections.Generic.List[string]
            foreach ($t in $ids) {
                $n = 0
                if ([int]::TryParse($t, [ref]$n) -and (Get-IdClass $n) -eq 'mod') { $removed.Add($t) }
                else { $keepIds.Add($t) }
            }
            if ($removed.Count -gt 0) {
                $line = $head + ($keepIds -join ',') + $tail
                $refs.Add(('{0}: 移除 MOD 零件 ID {1}' -f $file.Name, ($removed -join ',')))
            }
        }
        $kept.Add($line)
    }
    $keptLines[$file.Name] = $kept
    $tableStats[$file.Name] = @{ Kept = $kept.Count; Drop = $drop.Count; Parts = @{} }
}
foreach ($id in $part.Keys) {
    foreach ($f in $part[$id].Files.Keys) { $tableStats[$f].Parts[$id] = 1 }
}

# ---------- 3. 写导出的配置表 ----------
$outCfg = Join-Path $OutDir '配置表'
if (Test-Path $outCfg) { Remove-Item $outCfg -Recurse -Force }
New-Item -ItemType Directory -Force -Path $outCfg | Out-Null

foreach ($name in $keptLines.Keys) {
    Write-Text (Join-Path $outCfg $name) (($keptLines[$name] -join "`r`n") + "`r`n")
}

$dropReport = New-Object System.Collections.Generic.List[string]
$dropReport.Add('# 被剔除的 MOD 零件行（导出目录里不再包含）')
$dropReport.Add('# 生成时间: ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
$dropReport.Add('')
$totalDropped = 0
foreach ($name in ($dropped.Keys | Sort-Object)) {
    $dropReport.Add(('## {0}（{1} 行）' -f $name, $dropped[$name].Count))
    foreach ($l in $dropped[$name]) {
        $id = 0
        if ($l -match '^\s*([0-9]{1,10})') { $id = [int]$Matches[1] }
        $nm = Part-Name $id
        if ($nm) { $dropReport.Add(('  - {0}   ← {1}（ID {2}，MOD 零件）' -f $l.Trim(), $nm, $id)) }
        else { $dropReport.Add(('  - {0}   ← ID {1}，MOD 零件' -f $l.Trim(), $id)) }
        $totalDropped++
    }
    $dropReport.Add('')
}
if ($totalDropped -eq 0) { $dropReport.Add('（本次来源配置表中没有 MOD 零件行，无需剔除。）') }
$dropReport.Add(('合计剔除: {0} 行' -f $totalDropped))
$dropReport.Add('')
$dropReport.Add('# 被清理的 ID 引用（值里的 MOD 零件 ID）')
if ($refs.Count -eq 0) { $dropReport.Add('（无：所有 partIds / Ids 列表里都没有 MOD 零件 ID。）') }
else { foreach ($r in $refs) { $dropReport.Add('  - ' + $r) } }
Write-Text (Join-Path $outCfg '_剔除记录.txt') ($dropReport -join "`r`n")

# ---------- 4. 零件清单 ----------
$rows = New-Object System.Collections.Generic.List[object]
foreach ($id in ($part.Keys | Sort-Object)) {
    $info = $part[$id]
    $files = @($info.Files.Keys | Sort-Object)
    $fieldCount = 0
    $fieldSample = New-Object System.Collections.Generic.List[string]
    foreach ($f in $files) {
        $fieldCount += $info.Files[$f].Count
        foreach ($t in ($info.Files[$f] | Select-Object -First 2)) {
            if ($fieldSample.Count -lt 4) { $fieldSample.Add(('{0}:{1}' -f $f, $t)) }
        }
    }
    $cat = Part-Cat $id
    if ($cat -and $catZh.ContainsKey($cat)) { $catName = $catZh[$cat] }
    elseif ($cat) { $catName = $cat }
    else { $catName = '' }
    # '(other)' / 'other' / 空 都退回到「按配置表猜类别」，避免出现一堆「other」
    if (-not $catName -or $catName -eq 'other' -or $catName -eq '其它') {
        $catName = ''
        foreach ($f in $files) { if ($tableHint.ContainsKey($f)) { $catName = $tableHint[$f]; break } }
    }
    if (-not $catName) { $catName = '其它' }
    $src = if ($info.Class -eq 'plugin') { '插件生成' } else { '原版' }
    $rows.Add([pscustomobject]@{
        零件ID = $id
        中文名 = (Part-Name $id)
        英文名 = (Part-En $id)
        类别 = $catName
        来源 = $src
        涉及配置表 = ($files -join ', ')
        字段数 = $fieldCount
        字段示例 = ($fieldSample -join '; ')
    })
}

$csvOut = New-Object System.Collections.Generic.List[string]
$csvOut.Add('"零件ID","中文名","英文名","类别","来源","涉及配置表","字段数","字段示例"')
foreach ($r in ($rows | Sort-Object 类别, 零件ID)) {
    $csvOut.Add(('"{0}","{1}","{2}","{3}","{4}","{5}","{6}","{7}"' -f $r.零件ID, ($r.中文名 -replace '"','""'), ($r.英文名 -replace '"','""'), $r.类别, $r.来源, $r.涉及配置表, $r.字段数, ($r.字段示例 -replace '"','""')))
}
Write-Text (Join-Path $OutDir '零件清单.csv') ($csvOut -join "`r`n")

$vanillaCount = @($rows | Where-Object { $_.来源 -eq '原版' }).Count
$pluginCount = @($rows | Where-Object { $_.来源 -eq '插件生成' }).Count

$md = New-Object System.Collections.Generic.List[string]
$md.Add('# 被插件修改 / 添加数据的零件清单')
$md.Add('')
$md.Add('> 生成时间：' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
$md.Add('> 数据来源：`' + $ConfigDir + '`（MOD 零件行已整行剔除，明细见 `配置表\_剔除记录.txt`）')
$md.Add('')
$md.Add(('共 **{0}** 个零件：原版 **{1}** 个、插件生成 **{2}** 个；本次剔除 MOD 行 **{3}** 行。' -f $rows.Count, $vanillaCount, $pluginCount, $totalDropped))
$md.Add('')
$md.Add('## 一、按配置表统计')
$md.Add('')
$md.Add('| 配置表 | 保留行 | 剔除 MOD 行 | 涉及零件 |')
$md.Add('| --- | --- | --- | --- |')
foreach ($name in ($keptLines.Keys | Sort-Object)) {
    $md.Add(('| `{0}` | {1} | {2} | {3} |' -f $name, $tableStats[$name].Kept, $tableStats[$name].Drop, $tableStats[$name].Parts.Count))
}
$md.Add('')
$md.Add('## 二、按类别统计')
$md.Add('')
$md.Add('| 类别 | 零件数 |')
$md.Add('| --- | --- |')
foreach ($g in ($rows | Group-Object 类别 | Sort-Object Name)) {
    $md.Add(('| {0} | {1} |' -f $g.Name, $g.Count))
}
$md.Add('')
$md.Add('## 三、零件明细（按类别）')
foreach ($g in ($rows | Group-Object 类别 | Sort-Object Name)) {
    $md.Add('')
    $md.Add(('### {0}（{1} 个）' -f $g.Name, $g.Count))
    $md.Add('')
    $md.Add('| 零件ID | 名称 | 来源 | 涉及配置表 | 字段数 | 修改字段示例 |')
    $md.Add('| --- | --- | --- | --- | --- | --- |')
    foreach ($r in ($g.Group | Sort-Object 零件ID)) {
        $md.Add(('| {0} | {1} | {2} | {3} | {4} | {5} |' -f $r.零件ID, $r.中文名, $r.来源, $r.涉及配置表, $r.字段数, $r.字段示例))
    }
}
Write-Text (Join-Path $OutDir '零件清单.md') ($md -join "`r`n")

# ---------- 5. 零件数据明细（逐零件列出表.字段 = 值） ----------
$detail = New-Object System.Collections.Generic.List[string]
$detail.Add('# 零件数据明细（逐零件；只含原版与插件生成行，零 MOD）')
$detail.Add('# 生成时间: ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
$detail.Add('')
foreach ($id in ($part.Keys | Sort-Object)) {
    $info = $part[$id]
    $nm = Part-Name $id
    $src = if ($info.Class -eq 'plugin') { '插件生成' } else { '原版' }
    $detail.Add(('## {0}  {1}  [{2}]' -f $id, $(if ($nm) { $nm } else { '（无名称）' }), $src))
    foreach ($f in ($info.Files.Keys | Sort-Object)) {
        $pattern = ('^\s*' + $id + '\s*[\.=]')
        foreach ($l in $keptLines[$f]) {
            if ($l -match $pattern) { $detail.Add('  ' + $l.Trim()) }
        }
    }
    $detail.Add('')
}
Write-Text (Join-Path $OutDir '零件数据明细.txt') ($detail -join "`r`n")

# ---------- 6. 使用说明 ----------
$howto = @"
零件与配置表导出 —— 使用说明
========================================

一、这是什么
  这份导出是「NavalSuite 插件会修改或添加数据的零件」清单，以及它们对应的配置表副本。
  所有零件行只保留原版（游戏自带，ID 0..1578）与插件生成件（2992..3000）；
  MOD 零件行在导出时已整行剔除，明细见 配置表\_剔除记录.txt，复检结果见 校验报告.txt。
  本次共 $($rows.Count) 个零件（原版 $vanillaCount 个、插件生成 $pluginCount 个），配置表 $($keptLines.Keys.Count) 个文件。

二、目录内容
  零件清单.csv        零件 ID / 中英文名 / 类别 / 来源 / 涉及配置表 / 字段数（可用 Excel 打开）
  零件清单.md         同上，按类别分组，附按配置表与按类别的统计
  零件数据明细.txt    逐零件的「配置表.字段 = 值」全量明细
  配置表\             配置表副本（可直接替换使用），分两类：
      · 零件数据表：radars / weapons / loadouts / aircraft / perks / hidden（按零件 ID 写字段）
      · 全局参数表：ai / ammo / missiles / datalink / world / features / tools / parts / chaff / dock_panel_pos
        （没有零件 ID 键，但同属本插件会改的数据，一并导出以便完整复现）
  校验报告.txt        各表保留/剔除行数、零件计数、MOD 残留与 ID 引用复检结果

三、怎么用
  1) 想直接使用这份「干净配置」：把 配置表\*.txt 复制到
       <游戏目录>\BepInEx\config\NavalSuite\
     覆盖同名文件（建议先备份原文件），进游戏按 F5 热重载即可。
  2) 想核对某个零件被改了什么：在 零件清单.csv 里按零件 ID 或名称搜索，
     再到 零件数据明细.txt 看该零件的全部字段值。
  3) 想新增/移除 MOD 零件数据：改来源配置表后重新运行
       <项目根>\工具\tools\export_parts_tables.ps1
     脚本会按 ID 规则重新区分原版 / 插件生成 / MOD，并把 MOD 行剔除记录到 配置表\_剔除记录.txt。

四、ID 判定规则
  0..1578     原版零件（游戏自带）
  2992..3000  插件生成件：2992 倒角模具、2993..3000 补给/维修件（3001..3004 历史克隆机已废弃）
  其它        MOD 零件（不导出；partIds / Ids 列表里的 MOD ID 也会被清掉并记录）

五、注意
  - 导出的配置表是「快照」，不是插件本体；插件本身的开关与功能在 BepInEx\config\NavalSuite\ 里。
  - 本导出不包含任何游戏程序集、模型、贴图或 MOD 文件。
  - 以 `_` 开头的文件（`_part_defaults.txt` 原版数值快照、`_part_index.txt`、`_autofill.txt` 等）
    是插件运行期自动生成的缓存，换 mod / 改游戏文件后进游戏按 F3 会重导，因此不随本次导出。
"@
Write-Text (Join-Path $OutDir '使用说明.txt') $howto

# ---------- 7. 校验报告 ----------
$bad = New-Object System.Collections.Generic.List[string]
foreach ($f in (Get-ChildItem $outCfg -File -Filter '*.txt' | Where-Object { $_.Name -ne '_剔除记录.txt' })) {
    foreach ($l in [IO.File]::ReadAllLines($f.FullName, [Text.Encoding]::UTF8)) {
        if ($l -match '^\s*([0-9]{1,10})\s*[\.=]') {
            $id = [int]$Matches[1]
            if ((Get-IdClass $id) -eq 'mod') { $bad.Add(('{0}: {1}' -f $f.Name, $l.Trim())) }
        }
    }
}

$report = New-Object System.Collections.Generic.List[string]
$report.Add('零件与配置表导出 —— 校验报告')
$report.Add('生成时间: ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
$report.Add('来源目录: ' + $ConfigDir)
$report.Add('导出目录: ' + $OutDir)
$report.Add('')
$report.Add('## 一、配置表')
$report.Add('表名                   保留行   剔除MOD行   涉及零件')
foreach ($name in ($keptLines.Keys | Sort-Object)) {
    $report.Add(('{0,-22} {1,6} {2,11} {3,10}' -f $name, $tableStats[$name].Kept, $tableStats[$name].Drop, $tableStats[$name].Parts.Count))
}
$report.Add('')
$report.Add('## 二、零件')
$report.Add(('被修改/添加数据的零件: {0} 个' -f $rows.Count))
$report.Add(('  原版零件: {0} 个' -f $vanillaCount))
$pluginIds = @($rows | Where-Object { $_.来源 -eq '插件生成' } | ForEach-Object { $_.零件ID })
$pluginDesc = if ($pluginCount -gt 0) { ($pluginIds -join ',') } else { '当前配置里没有插件生成零件' }
$report.Add(('  插件生成: {0} 个（{1}）' -f $pluginCount, $pluginDesc))
$report.Add(('  MOD 零件剔除: {0} 个 ID / {1} 行' -f ((@($dropped.Values | ForEach-Object { $_ } | ForEach-Object { if ($_ -match '^\s*([0-9]{1,10})') { [int]$Matches[1] } }) | Sort-Object -Unique).Count), $totalDropped))
$report.Add('')
$report.Add('## 三、复检（导出目录内不允许出现 MOD 零件行）')
if ($bad.Count -eq 0) {
    $report.Add('[通过] 导出目录内所有零件行均为原版或插件生成，MOD 残留 = 0。')
} else {
    $report.Add(('[失败] 仍有 {0} 行 MOD 残留：' -f $bad.Count))
    foreach ($b in $bad) { $report.Add('  ' + $b) }
}
$report.Add('')
$report.Add('## 三之二、ID 引用清理（partIds / wingmanPartIds / fireControlRadarIds 等值里的 MOD 零件 ID）')
if ($refs.Count -eq 0) { $report.Add('[通过] 没有需要清理的 MOD 零件 ID 引用。') }
else {
    $report.Add(('已清理 {0} 处：' -f $refs.Count))
    foreach ($r in $refs) { $report.Add('  - ' + $r) }
}
$report.Add('')
$report.Add('## 四、判定规则与说明')
$report.Add('- ID 0..1578 = 原版；2992..3000 = 插件生成（2992 倒角模具、2993..3000 补给/维修件）；其余 = MOD（3001..3004 历史克隆机已废弃，配置里不再出现）。')
$report.Add('- 导出的配置表可直接作为「只含原版」的配置副本使用；插件生成件保留是因为它们由本插件创建，不依赖任何 MOD。')
$report.Add('- 每个 MOD 行的来源与名称见 配置表\_剔除记录.txt；零件字段值见 零件数据明细.txt。')
Write-Text (Join-Path $OutDir '校验报告.txt') ($report -join "`r`n")

Write-Host ('导出完成 -> ' + $OutDir)
Write-Host ('  零件 {0} 个（原版 {1} / 插件 {2}）；剔除 MOD {3} 行' -f $rows.Count, $vanillaCount, $pluginCount, $totalDropped)
Write-Host ('  复检 MOD 残留: ' + $bad.Count)
