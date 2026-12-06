# 补丁 v8：-Probe 增加飞机表输出（便于验证树节点与字段）
$ErrorActionPreference = 'Stop'
$ed = '<开发工作区>\navalsuite\editor.ps1'
$t = [IO.File]::ReadAllText($ed, [Text.Encoding]::UTF8)

$old = @'
                $i++
            }
        }
    }
    exit 0
}
'@ -replace "`r`n", "`n"

$new = @'
                $i++
            }
        }
    }
    $airNode = $null
    foreach ($tn in $root.Nodes) { if ("$($tn.Tag.Path)" -like '*aircraft.txt') { $airNode = $tn } }
    if ($airNode) {
        Load-Table $airNode.Tag.Path
        Build-PartNodes $airNode $airNode.Tag.Path
        "飞机表: 类别 $($airNode.Nodes.Count) 个"
        foreach ($cn in $airNode.Nodes) { "  $($cn.Text)" }
        $apick = $null
        foreach ($cn in $airNode.Nodes) {
            foreach ($n in $cn.Nodes) { if ($n.Text.StartsWith([string][char]0x25CF)) { $apick = $n; break } }
            if ($apick) { break }
        }
        if ($apick) {
            "选中飞机零件: $($apick.Text)"
            Show-PartRows $apick.Tag.Id
            "  → 表格行数: $($grid.Rows.Count)"
            $k = 0
            foreach ($row in $grid.Rows) {
                if ($k -ge 10) { break }
                "    [$($row.Cells[0].Value)] $($row.Cells[6].Value) / $($row.Cells[1].Value)  原版=$($row.Cells[2].Value)  值=$($row.Cells[3].Value)"
                $k++
            }
        }
    }
    exit 0
}
'@ -replace "`r`n", "`n"

if (-not $t.Contains($old)) { 'MISS probe-aircraft'; exit 1 }
$t = $t.Replace($old, $new)
[IO.File]::WriteAllText($ed, $t, (New-Object Text.UTF8Encoding($false)))
'ok probe-aircraft'
