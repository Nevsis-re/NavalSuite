# 核心逻辑单元测试：CfgTable 解析 / 宽松 ID 匹配 / 保存后注释与顺序不变
param(
    [string]$Managed = '<游戏目录>\NavalArt_Data\Managed',
    [string]$Core = '<游戏目录>\BepInEx\core',
    [string]$SuiteDll = (Join-Path $PSScriptRoot 'out\NavalSuite.dll')
)
$ErrorActionPreference = 'Stop'

$resolver = [System.ResolveEventHandler] {
    param($s, $e)
    $name = (New-Object System.Reflection.AssemblyName($e.Name)).Name
    foreach ($dir in @($Managed, $Core)) {
        $p = Join-Path $dir "$name.dll"
        if ([IO.File]::Exists($p)) { return [System.Reflection.Assembly]::Load([IO.File]::ReadAllBytes($p)) }
    }
    return $null
}
[System.AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)

$null = [System.Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $Managed 'Assembly-CSharp.dll')))
$null = [System.Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $Core '0Harmony.dll')))
$asm = [System.Reflection.Assembly]::Load([IO.File]::ReadAllBytes($SuiteDll))

$tblType = $asm.GetType('NavalSuite.Core.CfgTable')
if (-not $tblType) { throw '找不到 NavalSuite.Core.CfgTable' }

$tmp = Join-Path $env:TEMP ('ns_test_' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.txt')
$content = @(
    '# 头部注释',
    '# 第二行注释',
    '',
    '[导弹]',
    '13433415.missileMaxRange = 35    # 原版是 12',
    '934.missleMaxSpeed = 700',
    '',
    '# 尾部注释'
)
[IO.File]::WriteAllLines($tmp, $content, (New-Object Text.UTF8Encoding($true)))

$t = [Activator]::CreateInstance($tblType, @('test', $tmp))
$t.Reload()

$fail = 0
function Check([string]$name, [bool]$cond) {
    if ($cond) { "  PASS  $name" } else { $script:fail++; "  FAIL  $name" }
}

Check '精确取 float'        ($t.GetFloat('13433415', 'missileMaxRange', -1) -eq 35)
Check 'ResolveId 去掉(Clone)' ($t.ResolveId('13433415(Clone)') -eq '13433415')
Check 'ResolveId 带后缀名'    ($t.ResolveId('13433415(Clone) (1)') -eq '13433415')
Check '未知 ID 返回 null'     ($null -eq $t.ResolveId('999999999'))
Check 'Has(不存在的字段)'      (-not $t.Has('13433415', 'nope'))
Check 'Has(存在的字段)'        ($t.Has('13433415', 'missileMaxRange'))

$t.Set('13433415', 'damage', '1234')
$t.SetDefault('13433415', 'damage', '9999')      # 已存在 → 不覆盖
Check 'SetDefault 不覆盖已有值' ($t.GetFloat('13433415', 'damage', -1) -eq 1234)
$t.Save()

$after = [IO.File]::ReadAllLines($tmp, [Text.Encoding]::UTF8)
Check '注释行保留'       ($after -contains '# 头部注释' -and $after -contains '# 尾部注释')
Check '分组行保留'       ($after -contains '[导弹]')
Check '行尾注释保留'     (($after | Where-Object { $_ -match '^13433415\.missileMaxRange' }) -match '# 原版是 12')
Check '写入新字段'       (($after | Where-Object { $_ -match '^13433415\.damage' }) -ne $null)
Check '原字段值未变'     (($after | Where-Object { $_ -match '^13433415\.missileMaxRange' }) -match '= 35')
Check '行数只增不减'     ($after.Count -ge $content.Count)

# 重载后仍然可读
$t.Reload()
Check '保存后重载可读'   ($t.GetFloat('13433415', 'damage', -1) -eq 1234)

# 宽松匹配：配置里写片段 3343 也应该命中 13433415（取最长子串）
$t.Set('3343', 'probeValue', '7')
Check '子串宽松匹配'     ($t.GetFloat('3343', 'probeValue', -1) -eq 7)

Remove-Item $tmp -Force
""
if ($fail -gt 0) { "失败 $fail 项"; exit 1 } else { "全部通过"; exit 0 }
