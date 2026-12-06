# 给 editor.ps1 打补丁：加「原版值」列 + 填入原版按钮 + 读取 _part_defaults.txt
$p = Join-Path $PSScriptRoot 'editor.ps1'
$t = [IO.File]::ReadAllText($p)
$miss = New-Object System.Collections.Generic.List[string]
$hit = 0

$reps = @()

# ---- 1. 列定义：6 列（ID / 字段 / 原版值 / 值（覆盖） / 来源·百科 / 注释）
$old = @'
[void]$grid.Columns.Add((New-Col '零件 ID' 96 'MiddleLeft'))
[void]$grid.Columns.Add((New-Col '字段' 250 'MiddleLeft'))
$cVal = New-Col '值' 210 'MiddleLeft'
$cVal.DefaultCellStyle.BackColor = [Drawing.Color]::FromArgb(250, 252, 255)
[void]$grid.Columns.Add($cVal)
[void]$grid.Columns.Add((New-Col '来源 / 百科建议' 330 'MiddleLeft'))
$cNote = New-Col '注释' 300 'MiddleLeft'
$cNote.AutoSizeMode = 'Fill'
[void]$grid.Columns.Add($cNote)
'@
$new = @'
[void]$grid.Columns.Add((New-Col '零件 ID' 88 'MiddleLeft'))
[void]$grid.Columns.Add((New-Col '字段' 210 'MiddleLeft'))
$cDef = New-Col '原版值' 110 'MiddleLeft'
$cDef.ReadOnly = $true
$cDef.DefaultCellStyle.BackColor = [Drawing.Color]::FromArgb(243, 243, 238)
$cDef.DefaultCellStyle.ForeColor = [Drawing.Color]::FromArgb(70, 70, 70)
[void]$grid.Columns.Add($cDef)
$cVal = New-Col '值（覆盖）' 140 'MiddleLeft'
$cVal.DefaultCellStyle.BackColor = [Drawing.Color]::FromArgb(250, 252, 255)
[void]$grid.Columns.Add($cVal)
[void]$grid.Columns.Add((New-Col '来源 / 百科建议' 330 'MiddleLeft'))
$cNote = New-Col '注释' 280 'MiddleLeft'
$cNote.AutoSizeMode = 'Fill'
[void]$grid.Columns.Add($cNote)
'@
$reps += , @($old, $new, 'columns')

# ---- 2. Add-Row 增加原版值参数，并在其后追加原版值读取函数
$old = @'
function Add-Row([string]$id, [string]$prop, [string]$value, [string]$source, [string]$note, [int]$line, [bool]$ghost) {
    $idx = $grid.Rows.Add($id, $prop, $value, $source, $note)
    $row = $grid.Rows[$idx]
    $row.Tag = $line
    if ($ghost) {
        $row.DefaultCellStyle.ForeColor = [Drawing.Color]::FromArgb(105, 105, 105)
        $row.Cells[1].Style.ForeColor = [Drawing.Color]::FromArgb(40, 70, 140)
        $row.Cells[2].Style.BackColor = [Drawing.Color]::FromArgb(255, 252, 240)
    }
    return $row
}
'@
$new = @'
function Add-Row([string]$id, [string]$prop, [string]$vanilla, [string]$value, [string]$source, [string]$note, [int]$line, [bool]$ghost) {
    $idx = $grid.Rows.Add($id, $prop, $vanilla, $value, $source, $note)
    $row = $grid.Rows[$idx]
    $row.Tag = $line
    if ($ghost) {
        $row.DefaultCellStyle.ForeColor = [Drawing.Color]::FromArgb(105, 105, 105)
        $row.Cells[1].Style.ForeColor = [Drawing.Color]::FromArgb(40, 70, 140)
        $row.Cells[3].Style.BackColor = [Drawing.Color]::FromArgb(255, 252, 240)
    }
    return $row
}

# 原版数值：由插件（F3 或首次自动）导出到 _part_defaults.txt，键是 "part.<id>.<字段> = 值"
function Load-PartDefaults {
    $script:partDefaults = @{}
    if (-not $script:currentDir) { return }
    $f = Join-Path $script:currentDir '_part_defaults.txt'
    if (-not (Test-Path $f)) { return }
    foreach ($l in [IO.File]::ReadAllLines($f)) {
        $t = $l.Trim()
        if ($t.Length -eq 0) { continue }
        if ($t.StartsWith('#')) { $t = $t.TrimStart('#').Trim() }
        $eq = $t.IndexOf('=')
        if ($eq -le 0) { continue }
        $key = $t.Substring(0, $eq).Trim()
        $val = $t.Substring($eq + 1).Trim()
        $h = $val.IndexOf('#')
        if ($h -ge 0) { $val = $val.Substring(0, $h).Trim() }
        if (-not $key.StartsWith('part.')) { continue }
        $script:partDefaults[$key.Substring(5)] = $val
    }
}

function Get-Vanilla([string]$id, [string]$prop) {
    if (-not $script:partDefaults) { return '' }
    if (-not $id -or -not $prop) { return '' }
    $k = "$id.$prop"
    if ($script:partDefaults.ContainsKey($k)) { return $script:partDefaults[$k] }
    return ''
}
'@
$reps += , @($old, $new, 'addrow')

# ---- 3. Load-Catalogs 末尾加载原版值
$old = @'
            $script:partValues[$id][$field] = $val
        }
    }
}
'@
$new = @'
            $script:partValues[$id][$field] = $val
        }
    }

    Load-PartDefaults
}
'@
$reps += , @($old, $new, 'loadcatalogs')

# ---- 4. 状态栏「已填」改看第 4 列
$old = '    foreach ($row in $grid.Rows) { if (-not $row.IsNewRow -and "$($row.Cells[2].Value)".Trim().Length -gt 0) { $rows++ } }'
$new = '    foreach ($row in $grid.Rows) { if (-not $row.IsNewRow -and "$($row.Cells[3].Value)".Trim().Length -gt 0) { $rows++ } }'
$reps += , @($old, $new, 'status-filled')

# ---- 5. 表格视图
$old = '        [void](Add-Row $e.Id $e.Prop $e.Value $src $e.Note $d.Line $false)'
$new = '        [void](Add-Row $e.Id $e.Prop (Get-Vanilla $e.Id $e.Prop) $e.Value $src $e.Note $d.Line $false)'
$reps += , @($old, $new, 'tablerows')

# ---- 6. 零件视图（已有行 + 可选项行）
$old = @'
        $src = Get-Suggest $id $e.Prop
        [void](Add-Row $e.Id $e.Prop $e.Value $src $e.Note $d.Line $false)
'@
$new = @'
        $src = Get-Suggest $id $e.Prop
        [void](Add-Row $e.Id $e.Prop (Get-Vanilla $id $e.Prop) $e.Value $src $e.Note $d.Line $false)
'@
$reps += , @($old, $new, 'partrows-existing')

$old = @'
            $sug = Get-Suggest $id $f.Name
            [void](Add-Row $id $f.Name '' $sug $f.Doc -1 $true)
'@
$new = @'
            $sug = Get-Suggest $id $f.Name
            [void](Add-Row $id $f.Name (Get-Vanilla $id $f.Name) '' $sug $f.Doc -1 $true)
'@
$reps += , @($old, $new, 'partrows-ghost')

# ---- 7. 类别视图
$old = '        [void](Add-Row $e.Id $e.Prop $e.Value $nm $e.Note $d.Line $false)'
$new = '        [void](Add-Row $e.Id $e.Prop (Get-Vanilla $e.Id $e.Prop) $e.Value $nm $e.Note $d.Line $false)'
$reps += , @($old, $new, 'catrows')

# ---- 8. 筛选：扫全部列，只看已填时看第 4 列
$old = @'
        $show = $true
        if ($kw -ne '') {
            $show = ("$($row.Cells[0].Value)".IndexOf($kw, [StringComparison]::OrdinalIgnoreCase) -ge 0) -or
                    ("$($row.Cells[1].Value)".IndexOf($kw, [StringComparison]::OrdinalIgnoreCase) -ge 0) -or
                    ("$($row.Cells[2].Value)".IndexOf($kw, [StringComparison]::OrdinalIgnoreCase) -ge 0) -or
                    ("$($row.Cells[3].Value)".IndexOf($kw, [StringComparison]::OrdinalIgnoreCase) -ge 0) -or
                    ("$($row.Cells[4].Value)".IndexOf($kw, [StringComparison]::OrdinalIgnoreCase) -ge 0)
        }
        if ($show -and $chkOnlyFilled.Checked) {
            $show = "$($row.Cells[2].Value)".Trim().Length -gt 0
        }
'@
$new = @'
        $show = $true
        if ($kw -ne '') {
            $show = $false
            foreach ($cell in $row.Cells) {
                if ("$($cell.Value)".IndexOf($kw, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $show = $true; break }
            }
        }
        if ($show -and $chkOnlyFilled.Checked) {
            $show = "$($row.Cells[3].Value)".Trim().Length -gt 0
        }
'@
$reps += , @($old, $new, 'filter')

# ---- 9. 下方说明：加原版值与当前值
$old = @'
    $note = "$($row.Cells[4].Value)".Trim()
    if ($note) { [void]$sb.AppendLine("注释： $note") }
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('当前值： ' + "$($row.Cells[2].Value)")
'@
$new = @'
    $note = "$($row.Cells[5].Value)".Trim()
    if ($note) { [void]$sb.AppendLine("注释： $note") }
    [void]$sb.AppendLine('')
    $def = "$($row.Cells[2].Value)".Trim()
    $cur = "$($row.Cells[3].Value)".Trim()
    [void]$sb.AppendLine("原版值： " + $(if ($def) { $def } else { '（无记录）' }))
    [void]$sb.AppendLine("当前值： " + $(if ($cur) { "$cur（已覆盖原版）" } else { '（未覆盖，游戏里用原版值）' }))
'@
$reps += , @($old, $new, 'detail')

# ---- 10. 保存：值读第 4 列、注释读第 6 列
$old = @'
        $val = "$($row.Cells[2].Value)".Trim()
        $note = "$($row.Cells[4].Value)".Trim()
'@
$new = @'
        $val = "$($row.Cells[3].Value)".Trim()
        $note = "$($row.Cells[5].Value)".Trim()
'@
$reps += , @($old, $new, 'save')

# ---- 11. 工具条：新增「填入原版值」按钮
$old = "`$btnFolder = New-Object Windows.Forms.ToolStripButton('打开目录')"
$new = @'
$btnFillVanilla = New-Object Windows.Forms.ToolStripButton('填入原版值')
$btnFillVanilla.ToolTipText = '把选中行（或当前行）的值列填成原版数值'
$btnFolder = New-Object Windows.Forms.ToolStripButton('打开目录')
'@
$reps += , @($old, $new, 'btn-new')

$old = '[void]$tool.Items.AddRange(@($btnSave, $btnReload, $btnCheck, $btnIndex, $btnFolder, (New-Object Windows.Forms.ToolStripSeparator), $lblFind, $txtFind, $chkOnlyFilled, $lblPath))'
$new = '[void]$tool.Items.AddRange(@($btnSave, $btnReload, $btnCheck, $btnFillVanilla, $btnIndex, $btnFolder, (New-Object Windows.Forms.ToolStripSeparator), $lblFind, $txtFind, $chkOnlyFilled, $lblPath))'
$reps += , @($old, $new, 'btn-addrange')

$old = '$btnFolder.add_Click({ Start-Process explorer.exe -ArgumentList (''"'' + $script:currentDir + ''"'') })'
$new = @'
$btnFillVanilla.add_Click({
    if ($grid.CurrentRow -eq $null) { return }
    $n = 0
    foreach ($row in $grid.SelectedRows) {
        if ($row.IsNewRow) { continue }
        $vid = "$($row.Cells[0].Value)".Trim()
        $fld = "$($row.Cells[1].Value)".Trim()
        $def = Get-Vanilla $vid $fld
        if ($def.Length -gt 0) { $row.Cells[3].Value = $def; $n++ }
    }
    if ($n -eq 0) {
        $row = $grid.CurrentRow
        if (-not $row.IsNewRow) {
            $def = Get-Vanilla ("$($row.Cells[0].Value)".Trim()) ("$($row.Cells[1].Value)".Trim())
            if ($def.Length -gt 0) { $row.Cells[3].Value = $def; $n = 1 }
        }
    }
    if ($n -gt 0) {
        $script:dirty = $true
        Update-Status
        Show-Detail "已把 $n 行填成原版数值（点保存后才会写进配置文件；写进表里的值就成了覆盖）。"
    } else {
        Show-Detail "这些行没有原版数值。`r`n`r`n可能原因：`r`n- 该零件不是原版零件（mod 零件没有原版值）；`r`n- 插件还没导出 _part_defaults.txt（进游戏按 F3 导出一次）；`r`n- 这个字段本身没有原版概念（例如 minRange / tubeReloadTime 是插件新增的）。"
    }
})

$btnFolder.add_Click({ Start-Process explorer.exe -ArgumentList ('"' + $script:currentDir + '"') })
'@
$reps += , @($old, $new, 'btn-click')

# ---- 12. 自检/探针输出
$old = '        "样例: 249.missileMaxRange 建议 → " + (Get-Suggest ''249'' ''missileMaxRange'')'
$new = @'
        "样例: 249.missileMaxRange 建议 → " + (Get-Suggest '249' 'missileMaxRange')
        "原版数值: $($script:partDefaults.Count) 条  (211.maxRange 原版 = '" + (Get-Vanilla '211' 'maxRange') + "')"
        "样例: 211 原版/建议 → 原版 " + (Get-Vanilla '211' 'maxRange') + " / " + (Get-Suggest '211' 'maxRange')
'@
$reps += , @($old, $new, 'selftest')

$old = '                "    [$($row.Cells[0].Value)] $($row.Cells[1].Value) = $($row.Cells[2].Value)  | $($row.Cells[3].Value)"'
$new = '                "    [$($row.Cells[0].Value)] $($row.Cells[1].Value)  原版=$($row.Cells[2].Value)  值=$($row.Cells[3].Value)  | $($row.Cells[4].Value)"'
$reps += , @($old, $new, 'probe-dump')

foreach ($r in $reps) {
    $old = $r[0]; $new = $r[1]; $name = $r[2]
    if ($t.Contains($old)) {
        $t = $t.Replace($old, $new)
        $hit++
    } else {
        $miss.Add($name)
    }
}

[IO.File]::WriteAllText($p, $t, (New-Object Text.UTF8Encoding($true)))
"replaced: $hit  missed: $($miss.Count)"
if ($miss.Count -gt 0) { "  MISS: " + ($miss -join ', ') }
