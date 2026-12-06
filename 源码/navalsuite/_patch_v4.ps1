# editor.ps1 v4: 打开时自动补齐（游戏原版值 + 网页数据），每个零件 ID 只做一次
$p = Join-Path $PSScriptRoot 'editor.ps1'
$t = [IO.File]::ReadAllText($p)
$hit = 0
$miss = New-Object System.Collections.Generic.List[string]

function Apply([string]$name, [string]$old, [string]$new, [ref]$text) {
    if ($text.Value.Contains($old)) { $text.Value = $text.Value.Replace($old, $new); return $true }
    return $false
}

# ---------- 1. param 加 -AutoFill ----------
$old = @'
    [switch]$SelfTest,
    [switch]$Probe
)
'@
$new = @'
    [switch]$SelfTest,
    [switch]$Probe,
    [switch]$AutoFill
)
'@
if (Apply 'param' $old $new ([ref]$t)) { $hit++ } else { $miss.Add('param') }

$old = "if (-not `$SelfTest -and [Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') {"
$new = "if (-not `$SelfTest -and -not `$AutoFill -and [Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') {"
if (Apply 'sta-guard' $old $new ([ref]$t)) { $hit++ } else { $miss.Add('sta-guard') }

$old = '    $argList = @(''-STA'', ''-NoProfile'', ''-ExecutionPolicy'', ''Bypass'', ''-File'', "`"$PSCommandPath`"", ''-Dir'', "`"$Dir`"")'
$new = '    $argList = @(''-STA'', ''-NoProfile'', ''-ExecutionPolicy'', ''Bypass'', ''-File'', "`"$PSCommandPath`"", ''-Dir'', "`"$Dir`"")'
# 无需改：STA 分支只用于打开界面

# ---------- 2. 工具条按钮 ----------
$old = "`$btnFillVanilla = New-Object Windows.Forms.ToolStripButton('填入原版值')"
$new = @'
$btnFillVanilla = New-Object Windows.Forms.ToolStripButton('填入原版值')
$btnAutoFill = New-Object Windows.Forms.ToolStripButton('自动补齐')
$btnAutoFill.ToolTipText = '把还没配过的零件按百科数据补一行（每个零件只补一次）'
$btnAutoFillAll = New-Object Windows.Forms.ToolStripButton('重做全部')
$btnAutoFillAll.ToolTipText = '清掉"已补齐"记录，下次自动补齐会重新处理所有零件'
$chkAutoFill = New-Object Windows.Forms.ToolStripButton('打开自动补齐')
$chkAutoFill.CheckOnClick = $true
$chkAutoFill.Checked = $true
$chkAutoFill.ToolTipText = '勾选=每次打开编辑器自动补齐未处理过的零件；取消=只在点「自动补齐」时补'
'@
if (Apply 'btn-new' $old $new ([ref]$t)) { $hit++ } else { $miss.Add('btn-new') }

$old = '[void]$tool.Items.AddRange(@($btnSave, $btnReload, $btnCheck, $btnFillVanilla, $btnIndex, $btnFolder, (New-Object Windows.Forms.ToolStripSeparator), $lblFind, $txtFind, $chkOnlyFilled, $lblPath))'
$new = '[void]$tool.Items.AddRange(@($btnSave, $btnReload, $btnCheck, $btnFillVanilla, $btnAutoFill, $btnAutoFillAll, $chkAutoFill, $btnIndex, $btnFolder, (New-Object Windows.Forms.ToolStripSeparator), $lblFind, $txtFind, $chkOnlyFilled, $lblPath))'
if (Apply 'btn-addrange' $old $new ([ref]$t)) { $hit++ } else { $miss.Add('btn-addrange') }

# ---------- 3. 自动补齐相关函数（插到自检块之前） ----------
$funcs = @'
# ================= 自动补齐 =================
# 目标：打开编辑器时，把"网页抓到的百科数值"和"游戏里的原版数值"里
#       还没进配置表的部分补进去，并且**每个零件 ID 只补一次**（记在 _autofill.txt）。

function Get-GameDir {
    if (-not $script:currentDir) { return '' }
    try { return [IO.Path]::GetFullPath((Join-Path $script:currentDir '..\..\..')) } catch { return '' }
}

# 网页数据的两份聚合文件不存在就跑一次脚本（脚本已在部署时放到 <游戏目录>\tools\）
function Ensure-Pipeline {
    if (-not $script:currentDir) { return }
    $needIdx = -not (Test-Path (Join-Path $script:currentDir '_part_values.txt'))
    $needWiki = -not (Test-Path (Join-Path $script:currentDir '_wiki_defaults.txt'))
    if (-not ($needIdx -or $needWiki)) { return }

    $game = Get-GameDir
    $ps = (Get-Process -Id $PID).Path
    if ($needWiki) {
        $s = Join-Path $game 'tools\mode_fill.ps1'
        if (Test-Path $s) { try { & $ps -NoProfile -ExecutionPolicy Bypass -File $s -Quiet | Out-Null } catch { } }
    }
    if ($needIdx) {
        $s = Join-Path $game 'tools\part_index.ps1'
        if (Test-Path $s) { try { & $ps -NoProfile -ExecutionPolicy Bypass -File $s -Quiet | Out-Null } catch { } }
    }
    Load-Catalogs
}

function Get-AutoFillDone {
    $set = @{}
    if (-not $script:currentDir) { return $set }
    $f = Join-Path $script:currentDir '_autofill.txt'
    if (-not (Test-Path $f)) { return $set }
    foreach ($l in [IO.File]::ReadAllLines($f)) {
        $x = $l.Trim().TrimStart('#').Trim()
        if ($x -match '^\d+$') { $set[$x] = 1 }
    }
    return $set
}

function Save-AutoFillDone($set) {
    if (-not $script:currentDir) { return }
    $f = Join-Path $script:currentDir '_autofill.txt'
    $ids = @($set.Keys) | Sort-Object { [int]$_ }
    $out = New-Object System.Collections.Generic.List[string]
    $out.Add('# 已自动补齐过的零件 ID（每个 ID 只补一次；删掉某行就会重新补它）')
    $out.Add('# 想全部重来：点工具条「重做全部」，或直接删掉本文件。')
    foreach ($id in $ids) { $out.Add("# $id") }
    [IO.File]::WriteAllText($f, (($out -join "`r`n") + "`r`n"), (New-Object Text.UTF8Encoding($false)))
}

# 百科数值 → 该字段可直接写入的数字
function Get-SuggestValue([string]$id, [string]$field) {
    if (-not $id -or -not $script:partValues.ContainsKey($id)) { return '' }
    $v = $script:partValues[$id]
    switch ($field) {
        'maxRange'         { if ($v.ContainsKey('range_km'))     { return ([double]$v['range_km'] * 1000).ToString('0.###') } }
        'missileMaxRange'  { if ($v.ContainsKey('range_km'))     { return ([double]$v['range_km']).ToString('0.###') } }
        'reloadTime'       { if ($v.ContainsKey('rate_rpm'))     { $r = [double]$v['rate_rpm']; if ($r -gt 0) { return ([math]::Round(60 / $r, 2)).ToString('0.##') } } }
        'caliber'          { if ($v.ContainsKey('caliber_mm'))   { return ([double]$v['caliber_mm']).ToString('0.###') } }
        'damage'           { if ($v.ContainsKey('warhead_kg'))   { return ([double]$v['warhead_kg']).ToString('0.###') } }
        'interceptionRate' { if ($v.ContainsKey('intercept_pct')){ return ([double]$v['intercept_pct']).ToString('0.###') } }
        'missleMaxSpeed'   { if ($v.ContainsKey('speed_mach'))   { return ([double]$v['speed_mach']).ToString('0.###') } }
        'rangeAA'          { if ($v.ContainsKey('range_aa_km'))  { return ([double]$v['range_aa_km'] * 1000).ToString('0.###') } }
        'rangeAS'          { if ($v.ContainsKey('range_as_km'))  { return ([double]$v['range_as_km'] * 1000).ToString('0.###') } }
        'role' {
            $aa = if ($v.ContainsKey('range_aa_km')) { [double]$v['range_aa_km'] } else { 0 }
            $as = if ($v.ContainsKey('range_as_km')) { [double]$v['range_as_km'] } else { 0 }
            if ($aa -gt 0 -and $as -gt 0) { return 'BOTH' }
            if ($aa -gt 0) { return 'AA' }
            if ($as -gt 0) { return 'AS' }
        }
        default            { if ($v.ContainsKey($field)) { return "$($v[$field])" } }
    }
    return ''
}

# 表里已经写了哪些 "id.prop"
function Get-TableKeys([string]$path) {
    $set = @{}
    if (-not (Test-Path $path)) { return $set }
    foreach ($l in [IO.File]::ReadAllLines($path)) {
        $e = Split-Entry $l
        if ($e.Id.Length -eq 0 -or $e.Prop.Length -eq 0) { continue }
        $set["$($e.Id).$($e.Prop)"] = 1
    }
    return $set
}

function Add-TableLines([string]$path, $lines) {
    if ($lines.Count -eq 0) { return }
    $bytes = [IO.File]::ReadAllBytes($path)
    $hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
    $text = [IO.File]::ReadAllText($path)
    $crlf = [regex]::Matches($text, "`r`n").Count
    $lf = [regex]::Matches($text, "`n").Count
    $eol = if ($crlf -gt ($lf / 2)) { "`r`n" } else { "`n" }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append($text.TrimEnd())
    [void]$sb.Append($eol)
    foreach ($l in $lines) { [void]$sb.Append($l); [void]$sb.Append($eol) }
    [IO.File]::WriteAllText($path, $sb.ToString(), (New-Object Text.UTF8Encoding($hasBom)))
}

# 真正的补齐：weapons / radars 两张表，每个零件 ID 只处理一次
function Invoke-AutoFill([bool]$Force, [bool]$DryRun) {
    $res = [pscustomobject]@{ Ids = 0; Rows = 0; Tables = @(); Done = 0 }
    if (-not $script:currentDir) { return $res }

    $done = Get-AutoFillDone
    if ($Force -and -not $DryRun) { $done = @{} }

    foreach ($tab in @('weapons', 'radars')) {
        $path = Join-Path $script:currentDir ($tab + '.txt')
        if (-not (Test-Path $path)) { continue }
        $tableName = $tab
        $cats = if ($tab -eq 'weapons') { @('asm', 'sam', 'gun', 'ciws', 'aa', 'torpedo', 'depth') } else { @('radar') }

        Parse-Header $path
        $keys = Get-TableKeys $path
        $newLines = New-Object System.Collections.Generic.List[string]
        $ids = @($script:partIndex.Keys | Where-Object { $cats -contains $script:partIndex[$_].Cat } |
                 Sort-Object { [int]$_ })
        foreach ($id in $ids) {
            if ($done.ContainsKey($id)) { continue }
            $cat = Get-PartCat $id
            $fields = Get-SectionFields $cat
            $addedHere = 0
            foreach ($f in $fields) {
                $k = "$id.$($f.Name)"
                if ($keys.ContainsKey($k)) { continue }
                $val = Get-SuggestValue $id $f.Name
                if ($val -eq '') { continue }
                $newLines.Add("$k = $val    # 自动补齐（百科）")
                $keys[$k] = 1
                $addedHere++
            }
            $res.Ids++
            if (-not $DryRun) { $done[$id] = 1 }
        }
        if ($newLines.Count -gt 0 -and -not $DryRun) {
            Add-TableLines $path $newLines
            $res.Rows += $newLines.Count
            $res.Tables += "$tab(+$($newLines.Count))"
        } elseif ($newLines.Count -gt 0 -and $DryRun) {
            $res.Rows += $newLines.Count
            $res.Tables += "$tab(dry+$($newLines.Count))"
        }
    }

    if (-not $DryRun) {
        Save-AutoFillDone $done
        $res.Done = $done.Count
    }
    return $res
}

'@
$old = "if (`$SelfTest) {`r`n    if (-not [IO.Directory]::Exists(`$Dir)) { `"缺少目录: `$Dir`"; exit 1 }"
if ($t.Contains($old)) {
    $t = $t.Replace($old, $funcs + "if (`$SelfTest) {`r`n    if (-not [IO.Directory]::Exists(`$Dir)) { `"缺少目录: `$Dir`"; exit 1 }")
    $hit++
} else {
    $miss.Add('funcs-insert')
}

# ---------- 4. 自检里加一段 dry-run 统计 ----------
$old = '        "原版数值: $($script:partDefaults.Count) 条  (211.maxRange 原版 = ''" + (Get-Vanilla ''211'' ''maxRange'') + "'')"'
$new = @'
        "原版数值: $($script:partDefaults.Count) 条  (211.maxRange 原版 = '" + (Get-Vanilla '211' 'maxRange') + "')"
        $script:currentDir = $Dir
        $dry = Invoke-AutoFill $false $true
        "自动补齐(dry-run): 待处理零件 $($dry.Ids) 个，可补 $($dry.Rows) 行  已补过 $((Get-AutoFillDone).Count) 个  表: $($dry.Tables -join ', ')"
        "补齐样例: " + (Get-SuggestValue '211' 'maxRange') + " / " + (Get-SuggestValue '249' 'missileMaxRange')
'@
if (Apply 'selftest' $old $new ([ref]$t)) { $hit++ } else { $miss.Add('selftest') }

# ---------- 5. 按钮事件 ----------
$old = '$btnFolder.add_Click({ Start-Process explorer.exe -ArgumentList (''"'' + $script:currentDir + ''"'') })'
$new = @'
function Show-AutoFillResult($r, [string]$when) {
    $msg = "$when：处理零件 $($r.Ids) 个，写入 $($r.Rows) 行"
    if ($r.Tables.Count -gt 0) { $msg += "（$($r.Tables -join ', ')）" }
    $msg += "`r`n已补齐零件记录：$($r.Done) 个（_autofill.txt）"
    if ($r.Rows -eq 0) {
        $msg += "`r`n`r`n没有可补的新数据。可能原因：`r`n- 所有零件上次都补过了（点「重做全部」可重来）；`r`n- 百科数据还没生成（双击 <游戏目录>\生成百科数据.cmd）；`r`n- 这些零件的字段已经全部在表里了。"
    }
    [void][Windows.Forms.MessageBox]::Show($msg, 'Naval Suite')
}

$btnAutoFill.add_Click({
    $r = Invoke-AutoFill $false $false
    Show-AutoFillResult $r '自动补齐'
    if ($r.Rows -gt 0) {
        if ($script:currentFile) { Load-Table $script:currentFile }
        Refresh-Tree
    }
})

$btnAutoFillAll.add_Click({
    $r0 = [Windows.Forms.MessageBox]::Show('清掉"已补齐"记录，并重新把所有零件的百科数值补进表里？`r`n`r`n注意：只补"表里还没有的字段"，已有的值不会被覆盖。', '重做全部', 'YesNo', 'Question')
    if ($r0 -ne 'Yes') { return }
    $r = Invoke-AutoFill $true $false
    Show-AutoFillResult $r '重做全部'
    if ($script:currentFile) { Load-Table $script:currentFile }
    Refresh-Tree
})

$btnFolder.add_Click({ Start-Process explorer.exe -ArgumentList ('"' + $script:currentDir + '"') })
'@
if (Apply 'btn-click' $old $new ([ref]$t)) { $hit++ } else { $miss.Add('btn-click') }

# ---------- 6. 启动流程：命令行 -AutoFill + 打开时自动补齐 ----------
$old = @'
Refresh-Tree
[void]$form.ShowDialog()
'@
$new = @'
if ($AutoFill) {
    $script:currentDir = $Dir
    Ensure-Pipeline
    $r = Invoke-AutoFill $false $false
    "自动补齐: 处理零件 $($r.Ids) 个, 写入 $($r.Rows) 行, 已记录 $($r.Done) 个"
    if ($r.Tables.Count -gt 0) { "  表: " + ($r.Tables -join ', ') }
    "  原版数值: $($script:partDefaults.Count) 项" + $(if ($script:partDefaults.Count -eq 0) { '  (还没导出：进游戏按 F3)' } else { '' })
    exit 0
}

# 打开时先把缺失的网页数据生成出来，再按需自动补齐
Ensure-Pipeline
if ($chkAutoFill.Checked) {
    try {
        $af = Invoke-AutoFill $false $false
        if ($af.Rows -gt 0) { "自动补齐: 写入 $($af.Rows) 行" }
    } catch {
        "自动补齐失败: $($_.Exception.Message)"
    }
}

Refresh-Tree
[void]$form.ShowDialog()
'@
if (Apply 'startup' $old $new ([ref]$t)) { $hit++ } else { $miss.Add('startup') }

[IO.File]::WriteAllText($p, $t, (New-Object Text.UTF8Encoding($true)))
"replaced: $hit  missed: $($miss.Count)"
if ($miss.Count -gt 0) { "  MISS: " + ($miss -join ', ') }
