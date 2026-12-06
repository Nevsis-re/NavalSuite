# 补丁 v7：飞机表也能像武器表那样在左侧树里列出零件、点开看/改字段
# 用法：powershell -ExecutionPolicy Bypass -File _patch_v7.ps1
$ErrorActionPreference = 'Stop'
$ed = '<开发工作区>\navalsuite\editor.ps1'
$t = [IO.File]::ReadAllText($ed, [Text.Encoding]::UTF8)
$rep = New-Object System.Collections.Generic.List[string]

function TryReplace([string]$old, [string]$new, [string]$tag) {
    if (-not $t.Contains($old)) { $rep.Add("MISS $tag"); return }
    $script:t = $t.Replace($old, $new)
    $rep.Add("ok $tag")
}

# 1. 把 aircraft 当成「有零件列表」的表
TryReplace "    return (`$n -eq 'weapons' -or `$n -eq 'radars')" "    return (`$n -eq 'weapons' -or `$n -eq 'radars' -or `$n -eq 'aircraft')" 'parts-table'

# 2. 飞机表额外列出所有导出了 aircraftType 的原版飞机
$oldCat = @'
    if ($wantCats.Count -gt 0) {
        foreach ($id in $script:partIndex.Keys) {
            $c = $script:partIndex[$id].Cat
            if ($wantCats -notcontains $c) { continue }
            if ($seen.ContainsKey($id)) { continue }
            $seen[$id] = 1
            $set.Add($id)
        }
    }
    return , $set
'@ -replace "`r`n", "`n"
$newCat = @'
    if ($wantCats.Count -gt 0) {
        foreach ($id in $script:partIndex.Keys) {
            $c = $script:partIndex[$id].Cat
            if ($wantCats -notcontains $c) { continue }
            if ($seen.ContainsKey($id)) { continue }
            $seen[$id] = 1
            $set.Add($id)
        }
    }
    # 飞机表：把所有导出过 aircraftType 的原版飞机也列出来（不管配没配），方便逐架改
    if ($tableName -eq 'aircraft') {
        foreach ($k in $script:partDefaults.Keys) {
            if ($k -notmatch '\.aircraftType$') { continue }
            $aid = $k.Substring(0, $k.Length - 13)
            if ($aid.Length -eq 0) { continue }
            if ($seen.ContainsKey($aid)) { continue }
            $seen[$aid] = 1
            $set.Add($aid)
        }
    }
    return , $set
'@ -replace "`r`n", "`n"
TryReplace $oldCat $newCat 'catalog-aircraft'

# 3. 类别标签补机种
$oldLab = "    'other' = '其他零件'"
$newLab = @'
    'other' = '其他零件'
    'f' = '战斗机'; 'b' = '轰炸机'; 'tb' = '鱼雷机'; 'db' = '俯冲轰炸机'; 'r' = '侦察机'
    'unknown' = '未分类（没有 aircraftType 数据）'
'@ -replace "`r`n", "`n"
$cnt = ([regex]::Matches($t, [regex]::Escape($oldLab))).Count
if ($cnt -ne 1) { $rep.Add("MISS cat-label (count=$cnt)") } else {
    $t = $t.Replace($oldLab, $newLab.TrimEnd("`n"))
    $rep.Add('ok cat-label')
}

# 4. Build-PartNodes：飞机按机种分节点
$oldBy = @'
    $byCat = @{}
    foreach ($id in $ids) {
        $c = Get-PartCat $id
        if (-not $c) { $c = 'other' }
'@ -replace "`r`n", "`n"
$newBy = @'
    $byCat = @{}
    foreach ($id in $ids) {
        $c = Get-PartCat $id
        if ($tableName -eq 'aircraft') {
            $ak = Get-AirTypeKeyFromPart $id
            if ($ak.Length -gt 0) { $c = $ak } else { $c = 'unknown' }
        }
        if (-not $c) { $c = 'other' }
'@ -replace "`r`n", "`n"
TryReplace $oldBy $newBy 'bycat-aircraft'

# 5. 飞机表的字段清单 = 所有分节字段合并（武器表还是按类别分节）
$oldRows = 'function Show-PartRows([string]$id) {'
$newRows = @'
# 飞机表的分节是按机种的，不是按类别：把全部分节的字段合并去重，逐条列给这个零件
function Get-FieldsForPart([string]$id, [string]$cat) {
    if ($script:currentTableName -ne 'aircraft') { return (Get-SectionFields $cat) }
    $out = New-Object System.Collections.Generic.List[object]
    $seen = @{}
    foreach ($s in $script:sections) {
        foreach ($fd in $s.Fields) {
            if ($null -eq $fd) { continue }
            if ("$($fd.Name)".Length -eq 0) { continue }
            if ($seen.ContainsKey($fd.Name)) { continue }
            $seen[$fd.Name] = 1
            $out.Add($fd)
        }
    }
    return , $out
}

function Show-PartRows([string]$id) {
'@ -replace "`r`n", "`n"
TryReplace $oldRows $newRows 'fields-for-part'

$cnt2 = ([regex]::Matches($t, [regex]::Escape('    foreach ($f in (Get-SectionFields $cat)) {'))).Count
if ($cnt2 -ne 1) { $rep.Add("MISS rows-call (count=$cnt2)") } else {
    $t = $t.Replace('    foreach ($f in (Get-SectionFields $cat)) {', '    foreach ($f in (Get-FieldsForPart $id $cat)) {')
    $rep.Add('ok rows-call')
}

# 6. 详情面板给飞机显示机种
$oldDetail = @'
    if ($cat) {
        $lab = if ($script:CatLabel.ContainsKey($cat)) { $script:CatLabel[$cat] } else { $cat }
        [void]$sb.AppendLine("类别： $lab")
    }
'@ -replace "`r`n", "`n"
$newDetail = @'
    if ($cat) {
        $lab = if ($script:CatLabel.ContainsKey($cat)) { $script:CatLabel[$cat] } else { $cat }
        [void]$sb.AppendLine("类别： $lab")
    }
    if ($script:currentTableName -eq 'aircraft') {
        $ak = Get-AirTypeKeyFromPart $id
        if ($ak.Length -gt 0 -and $script:CatLabel.ContainsKey($ak)) {
            [void]$sb.AppendLine("机种： $($script:CatLabel[$ak])（$ak）")
        } else {
            [void]$sb.AppendLine('机种： 未分类（_part_defaults.txt 里没有这个零件的 aircraftType；进游戏按 F3 导出一次就有了）')
        }
    }
'@ -replace "`r`n", "`n"
TryReplace $oldDetail $newDetail 'detail-airtype'

[IO.File]::WriteAllText($ed, $t, (New-Object Text.UTF8Encoding($false)))
$rep -join '  |  '
