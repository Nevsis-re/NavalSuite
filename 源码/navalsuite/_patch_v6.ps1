# 补丁 v6：恢复「从 ID 复制组件 / 模型」输入框；空值改成注释行（不写表 = 直接继承克隆源）
# 用法：powershell -ExecutionPolicy Bypass -File _patch_v6.ps1
$ErrorActionPreference = 'Stop'
$root = '<开发工作区>\navalsuite'
$ed = Join-Path $root 'editor.ps1'
$tbl = Join-Path $root 'Core\Tables.cs'

$t = [IO.File]::ReadAllText($ed, [Text.Encoding]::UTF8)
$report = New-Object System.Collections.Generic.List[string]

function Cut([string]$text, [string]$startMark, [string]$endMark) {
    $i = $text.IndexOf($startMark)
    if ($i -lt 0) { return $null }
    $j = $text.IndexOf($endMark, $i + $startMark.Length)
    if ($j -lt 0) { return $null }
    return @{ Start = $i; End = $j }
}

# ---------- 1. Get-AirNewEntryTemplate 整体替换 ----------
$newTpl = @'
# 新建飞机的模板：身份字段写死；数值全部以 # 注释列出（不写入表 = 直接继承克隆源）
function Get-AirNewEntryTemplate([string]$cloneId, [string]$visualId, [string]$sectionKey = '') {
    $key = $sectionKey
    if ($key.Length -eq 0) { $key = Get-AirTypeKeyFromPart $cloneId }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('# 新建飞机：上面填「克隆源 ID」「外观模型 ID」，这里只需要改你想改的行。')
    [void]$sb.AppendLine('# 下面 # 开头的行只是「克隆源的原版值」参考，不会写进表 —— 没写的字段直接继承克隆源。')
    [void]$sb.AppendLine('# 想让某个字段和克隆源不同，就把那一行行首的 # 删掉，再改成你的值。')
    [void]$sb.AppendLine("cloneFrom = $cloneId    # 从哪个原版零件复制组件（也认 cloneOf）")
    if ($visualId.Length -gt 0 -and $visualId -ne $cloneId) {
        [void]$sb.AppendLine("visualId = $visualId    # 外观换用这个零件的模型（也认 visualOf）")
    } else {
        [void]$sb.AppendLine('# visualId =    # 想换外观模型：删掉行首 #，写上零件 ID')
    }
    if ($key.Length -gt 0) {
        [void]$sb.AppendLine("aircraftType = $key    # 机种：f 战斗机 / b 轰炸机 / tb 鱼雷机 / db 俯冲轰炸机 / r 侦察机")
    } else {
        [void]$sb.AppendLine('aircraftType =    # 机种必填：f / b / tb / db / r（克隆源没有 aircraftType 原版值时）')
    }
    [void]$sb.AppendLine('')
    foreach ($f in (Get-AirFieldsForKey $key)) {
        $v = Get-PartDefault $cloneId $f
        $doc = Get-FieldZh $f
        if ($v.Length -gt 0) {
            [void]$sb.AppendLine(("# {0} = {1}    # {2}（继承克隆源；要改就删掉行首 #）" -f $f, $v, $doc))
        } else {
            [void]$sb.AppendLine(("# {0} =    # {1}（克隆源没有这项原版值；要写就删掉行首 #）" -f $f, $doc))
        }
    }
    return $sb.ToString().TrimEnd()
}
'@ -replace "`r`n", "`n"

$m = Cut $t 'function Get-AirNewEntryTemplate([string]$cloneId, [string]$visualId) {' "`nfunction Get-DefaultIdFor("
if ($null -eq $m) { $report.Add('MISS get-air-template') } else {
    $t = $t.Substring(0, $m.Start) + $newTpl + "`n" + $t.Substring($m.End + 1)
    $report.Add('ok get-air-template')
}

# ---------- 2. 对话框：新增克隆源 / 外观模型输入框，正文框下移 ----------
$oldDlg = @'
    $lbl3 = New-Object Windows.Forms.Label
    $lbl3.Text = '字段（只填等号后面；空着的不会写入；行首 # 是说明）'
    $lbl3.Location = New-Object Drawing.Point(14, 84)
    $lbl3.Size = New-Object Drawing.Size(660, 20)
    $lbl3.ForeColor = [Drawing.Color]::FromArgb(90, 90, 90)
    $dlg.Controls.Add($lbl3)

    $txtBody = New-Object Windows.Forms.TextBox
    $txtBody.Location = New-Object Drawing.Point(14, 106)
    $txtBody.Size = New-Object Drawing.Size(664, 400)
'@ -replace "`r`n", "`n"

$newDlg = @'
    $lbl3 = New-Object Windows.Forms.Label
    $lbl3.Text = '字段（只填等号后面；行首 # 的行不会写入 —— 也就是直接继承克隆源）'
    $lbl3.Location = New-Object Drawing.Point(14, 84)
    $lbl3.Size = New-Object Drawing.Size(660, 20)
    $lbl3.ForeColor = [Drawing.Color]::FromArgb(90, 90, 90)
    $dlg.Controls.Add($lbl3)

    $lblClone = New-Object Windows.Forms.Label
    $lblClone.Text = '克隆源 ID'
    $lblClone.Location = New-Object Drawing.Point(14, 114)
    $lblClone.Size = New-Object Drawing.Size(70, 22)
    $lblClone.ForeColor = [Drawing.Color]::FromArgb(30, 80, 140)
    $lblClone.Visible = $false
    $dlg.Controls.Add($lblClone)

    $txtClone = New-Object Windows.Forms.TextBox
    $txtClone.Location = New-Object Drawing.Point(90, 111)
    $txtClone.Size = New-Object Drawing.Size(110, 24)
    $txtClone.Visible = $false
    $dlg.Controls.Add($txtClone)

    $lblVisual = New-Object Windows.Forms.Label
    $lblVisual.Text = '外观模型 ID（可空 = 同克隆源）'
    $lblVisual.Location = New-Object Drawing.Point(214, 114)
    $lblVisual.Size = New-Object Drawing.Size(190, 22)
    $lblVisual.ForeColor = [Drawing.Color]::FromArgb(30, 80, 140)
    $lblVisual.Visible = $false
    $dlg.Controls.Add($lblVisual)

    $txtVisual = New-Object Windows.Forms.TextBox
    $txtVisual.Location = New-Object Drawing.Point(410, 111)
    $txtVisual.Size = New-Object Drawing.Size(110, 24)
    $txtVisual.Visible = $false
    $dlg.Controls.Add($txtVisual)

    $txtBody = New-Object Windows.Forms.TextBox
    $txtBody.Location = New-Object Drawing.Point(14, 142)
    $txtBody.Size = New-Object Drawing.Size(664, 364)
'@ -replace "`r`n", "`n"

if (-not $t.Contains($oldDlg)) { $report.Add('MISS dlg-controls') } else {
    $t = $t.Replace($oldDlg, $newDlg)
    $report.Add('ok dlg-controls')
}

# ---------- 3. $doPrepare 的飞机分支：用输入框，不再弹两次对话框 ----------
$oldPrep = @'
        # 飞机「＋按 ID 新建飞机」：先问克隆源和模型，再用克隆源的原版值填模板
        if ($tp.Table -eq 'aircraft' -and "$($tp.Section)".StartsWith([string][char]0xFF0B)) {
            $clone = Ask-Text '新建飞机（1/2）' '克隆自哪个零件？写原版零件 ID（例：762）。会用它的原版数据当默认值。' ''
            if ($null -eq $clone -or $clone.Length -eq 0) {
                $txtBody.Text = '# 先填克隆源零件 ID，再点「准备字段」' + "`r`n" + '# （克隆源就是原版里那架同型飞机，例：762）'
                & $countFilled
                return
            }
            $visual = Ask-Text '新建飞机（2/2）' '用哪个零件的模型？写零件 ID；直接确定 = 同克隆源。' $clone
            if ($null -eq $visual -or $visual.Length -eq 0) { $visual = $clone }
            $txtBody.Text = Get-AirNewEntryTemplate $clone $visual
            # 新零件号由用户自己填，别帮他猜
            if ("$($txtId.Text)".Trim() -match '^type\.') { $txtId.Text = '' }
            & $countFilled
            return
        }
'@ -replace "`r`n", "`n"

$newPrep = @'
        # 飞机：对话框上直接有「克隆源 ID」「外观模型 ID」两个输入框
        $sec = "$($tp.Section)"
        $isAir = ($tp.Table -eq 'aircraft')
        $lblClone.Visible = $isAir
        $txtClone.Visible = $isAir
        $lblVisual.Visible = $isAir
        $txtVisual.Visible = $isAir
        if ($isAir) {
            $secKey = ''
            if ($sec -match '^TB\s') { $secKey = 'tb' }
            elseif ($sec -match '^DB\s') { $secKey = 'db' }
            elseif ($sec -match '^F\s') { $secKey = 'f' }
            elseif ($sec -match '^B\s') { $secKey = 'b' }
            elseif ($sec -match '^R\s') { $secKey = 'r' }
            $isNew = $sec.StartsWith([string][char]0xFF0B) -or ("$($txtId.Text)".Trim() -match '^\d+$')
            $clone = "$($txtClone.Text)".Trim()
            $visual = "$($txtVisual.Text)".Trim()
            if ($clone.Length -gt 0) {
                $txtBody.Text = Get-AirNewEntryTemplate $clone $visual $secKey
                if ($isNew -and "$($txtId.Text)".Trim() -match '^type\.') { $txtId.Text = '' }
                & $countFilled
                return
            }
            if ($isNew) {
                $txtBody.Text = '# 新建飞机要填上面的「克隆源 ID」：原版同型飞机的零件 ID（例：762）。' + "`r`n" + '# 外观模型可以留空（默认用克隆源的模型），然后点「准备字段」。' + "`r`n" + '# 想整类调数值（不带具体零件）就用 F / B / TB / DB / R 分节，ID 会自动填 type.f 这种。'
                & $countFilled
                return
            }
        }
'@ -replace "`r`n", "`n"

if (-not $t.Contains($oldPrep)) { $report.Add('MISS do-prepare') } else {
    $t = $t.Replace($oldPrep, $newPrep)
    $report.Add('ok do-prepare')
}

[IO.File]::WriteAllText($ed, $t, (New-Object Text.UTF8Encoding($false)))

# ---------- 4. 表头：＋按 ID 新建飞机 段补全身份字段 ----------
function BuildAirNewSection {
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('# 【' + [char]0xFF0B + '按 ID 新建飞机】')
    $lines.Add('#   新建飞机选这一节：对话框上会多出「克隆源 ID」「外观模型 ID」两个输入框，')
    $lines.Add('#   编辑器用克隆源的原版值铺一份模板，数值全是注释行 —— 只把要改的那几行行首 # 删掉。')
    $lines.Add('#   没删 # 的字段不会写进表，插件会直接继承克隆源（省得表里堆一堆和原版一样的值）。')
    $lines.Add('#   已有的克隆件也能在这改：ID 填 3003，删掉对应行行首 # 再改值。')
    $fields = @(
        @('cloneFrom', '从哪个原版零件复制组件（克隆源，新建时必填，例：762）'),
        @('cloneOf', '同上（旧写法，插件 cloneFrom / cloneOf 两个都认）'),
        @('visualId', '外观换成另一个零件的模型（可选，空 = 同 cloneFrom）'),
        @('visualOf', '同上（旧写法）'),
        @('name', '新显示名（只影响 UI）'),
        @('aircraftType', '机种：f 战斗机 / b 轰炸机 / tb 鱼雷机 / db 俯冲轰炸机 / r 侦察机'),
        @('basePartId', '库存里挂在哪个母型下面（空 = 不挂，直接平铺）'),
        @('hideCloneRenderers', '是否隐藏克隆源自己的模型（1=隐藏）'),
        @('hideFromInventory', '是否从库存隐藏（1=隐藏）')
    )
    foreach ($p in $fields) {
        $lines.Add('# ' + $p[0].PadRight(21) + ' ' + $p[1])
    }
    return ($lines -join "`n")
}

$airNew = BuildAirNewSection

# 4a. 游戏目录的 aircraft.txt（CRLF）
$txtPath = '<旧项目根>\BepInEx\config\NavalSuite\aircraft.txt'
if (Test-Path $txtPath) {
    $s = [IO.File]::ReadAllText($txtPath, [Text.Encoding]::UTF8)
    $i = $s.IndexOf('# 【' + [char]0xFF0B + '按 ID 新建飞机】')
    if ($i -lt 0) { $report.Add('MISS aircraft.txt-section') } else {
        $s = $s.Substring(0, $i) + ($airNew -replace "`n", "`r`n") + "`r`n"
        [IO.File]::WriteAllText($txtPath, $s, (New-Object Text.UTF8Encoding($false)))
        $report.Add('ok aircraft.txt-section')
    }
}

# 4b. Tables.cs 的 aircraft 表头（verbatim 字符串，LF）
$c = [IO.File]::ReadAllText($tbl, [Text.Encoding]::UTF8)
$i2 = $c.IndexOf('# 【' + [char]0xFF0B + '按 ID 新建飞机】')
if ($i2 -lt 0) { $report.Add('MISS Tables.cs-section') } else {
    $j2 = $c.IndexOf('";', $i2)
    if ($j2 -lt 0) { $report.Add('MISS Tables.cs-end') } else {
        $c = $c.Substring(0, $i2) + $airNew + "`n" + $c.Substring($j2)
        [IO.File]::WriteAllText($tbl, $c, (New-Object Text.UTF8Encoding($false)))
        $report.Add('ok Tables.cs-section')
    }
}

$report -join '  |  '
