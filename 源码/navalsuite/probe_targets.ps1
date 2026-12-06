param(
    [string]$SuiteDll = (Join-Path $PSScriptRoot 'out\NavalSuite_radar.dll')
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$managed = '<游戏目录>\NavalArt_Data\Managed'
$core    = '<游戏目录>\BepInEx\core'

$onResolve = [System.ResolveEventHandler]{
    param($s, $e)
    $n = ($e.Name -split ',')[0]
    foreach ($d in @($managed, $core)) {
        $p = Join-Path $d ($n + '.dll')
        if (Test-Path $p) { return [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($p)) }
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($onResolve)

function LoadAsm($path) { [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($path)) }

$ac = LoadAsm (Join-Path $managed 'Assembly-CSharp.dll')
$suite = LoadAsm $SuiteDll
'Assembly-CSharp: ' + $ac.GetName().Name + ' types=' + $ac.GetTypes().Count
'Suite refs: ' + (($suite.GetReferencedAssemblies() | ForEach-Object { $_.Name }) -join ', ')

$tmpAsmName = ($suite.GetReferencedAssemblies() | Where-Object { $_.Name -like '*TextMeshPro*' } | Select-Object -First 1)
if ($tmpAsmName) {
    $p = Join-Path $managed ($tmpAsmName.Name + '.dll')
    'TMP dll: ' + $p + ' exists=' + (Test-Path $p)
}

$names = @(
    @('TMPro.TextMeshProUGUI', 'set_text'),
    @('TMPro.TextMeshPro', 'set_text'),
    @('TMPro.TMP_Text', 'set_text'),
    @('SquadronCommandAI', 'Tick'),
    @('Ship_Manager', 'SquadSortie')
)
$flags = [Reflection.BindingFlags]'Public,NonPublic,Instance,Static,FlattenHierarchy'
foreach ($pair in $names) {
    $tn = $pair[0]; $mn = $pair[1]
    $t = $ac.GetType($tn)
    if (-not $t) {
        $tmpA = $suite.GetReferencedAssemblies() | Where-Object { $_.Name -like '*TextMeshPro*' } | Select-Object -First 1
        if ($tmpA) {
            $tp = Join-Path $managed ($tmpA.Name + '.dll')
            if (Test-Path $tp) { $t = (LoadAsm $tp).GetType($tn) }
        }
    }
    if (-not $t) { 'TYPE MISSING: ' + $tn; continue }
    $all = @($t.GetMethods($flags) | Where-Object { $_.Name -eq $mn })
    '--- ' + $tn + '.' + $mn + ' visible=' + $all.Count
    foreach ($m in $all) {
        $ps = ($m.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ','
        '    decl=' + $m.DeclaringType.FullName + ' params=(' + $ps + ')'
    }
}
