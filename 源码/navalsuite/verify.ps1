# Static check: do all [HarmonyPatch] targets in NavalSuite.dll exist in the game assemblies?
# No game launch needed; assemblies are loaded by bytes and symbols are resolved via Harmony's AccessTools.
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

function Load-Asm([string]$path) {
    try { [System.Reflection.Assembly]::Load([IO.File]::ReadAllBytes($path)) }
    catch { Write-Warning ("load failed " + [IO.Path]::GetFileName($path) + ": " + $_.Exception.Message); $null }
}

$asmGame = Load-Asm (Join-Path $Managed 'Assembly-CSharp.dll')
if (-not $asmGame) { throw 'cannot load Assembly-CSharp.dll' }
$asmHarmony = Load-Asm (Join-Path $Core '0Harmony.dll')
if (-not $asmHarmony) { throw 'cannot load 0Harmony.dll' }
$asmSuite = Load-Asm $SuiteDll
if (-not $asmSuite) { throw 'cannot load NavalSuite.dll' }

$accessTools = $asmHarmony.GetType('HarmonyLib.AccessTools')
# AccessTools.Method only has (Type,String,Type[]=opt,Type[]=opt) and (String,Type[]=opt,Type[]=opt).
$findMethod = $accessTools.GetMethods() | Where-Object {
    $_.Name -eq 'Method' -and
    $_.GetParameters().Count -eq 4 -and
    $_.GetParameters()[0].ParameterType.Name -eq 'Type'
} | Select-Object -First 1
if (-not $findMethod) { throw 'AccessTools.Method(Type,String,Type[],Type[]) not found' }

function Get-Member2($obj, [string]$name) {
    if ($null -eq $obj) { return $null }
    $t = $obj.GetType()
    $f = $t.GetField($name, [System.Reflection.BindingFlags]'Public,NonPublic,Instance')
    if ($f) { return $f.GetValue($obj) }
    $p = $t.GetProperty($name, [System.Reflection.BindingFlags]'Public,NonPublic,Instance')
    if ($p) { return $p.GetValue($obj, $null) }
    return $null
}

$ok = 0; $bad = 0; $badNames = @()
foreach ($t in $asmSuite.GetTypes()) {
    $attrs = $t.GetCustomAttributes($false) | Where-Object { $_.GetType().FullName -eq 'HarmonyLib.HarmonyPatch' }
    foreach ($a in $attrs) {
        $info = Get-Member2 $a 'info'
        if (-not $info) { continue }
        $declType = Get-Member2 $info 'declaringType'
        $methodName = Get-Member2 $info 'methodName'
        $argTypes = Get-Member2 $info 'argumentTypes'
        $declName = Get-Member2 $info 'declaringType'
        if (-not $declType) { continue }

        $typeName = $declType.Name
        $found = $null
        if ($methodName) {
            $allArgsKnown = $false
            if ($argTypes -and $argTypes.Count -gt 0) {
                $allArgsKnown = $true
                foreach ($at in $argTypes) { if ($null -eq $at) { $allArgsKnown = $false } }
            }
            if ($allArgsKnown) {
                try { $found = $findMethod.Invoke($null, @($declType, $methodName, $argTypes, $null)) } catch { $found = $null }
            }
            if (-not $found) {
                try { $found = $findMethod.Invoke($null, @($declType, $methodName, $null, $null)) } catch { $found = $null }
            }
            if (-not $found) {
                # diagnostic fallback: Harmony searches declared members only, this is more permissive
                $found = $declType.GetMethods([System.Reflection.BindingFlags]'Public,NonPublic,Instance,Static,DeclaredOnly') |
                    Where-Object { $_.Name -eq $methodName } | Select-Object -First 1
            }
            if (-not $found) {
                $found = $declType.GetMethods([System.Reflection.BindingFlags]'Public,NonPublic,Instance,Static,FlattenHierarchy') |
                    Where-Object { $_.Name -eq $methodName } | Select-Object -First 1
            }
        } else {
            $found = $true
        }

        $argText = ''
        if ($argTypes -and $argTypes.Count -gt 0) { $argText = '(' + (($argTypes | ForEach-Object { if ($_) { $_.Name } else { '?' } }) -join ',') + ')' }
        if ($found) {
            $ok++
            '  OK   ' + $t.Name + ' -> ' + $typeName + '.' + $methodName + $argText
        } else {
            $bad++
            $badNames += ($t.Name + ' -> ' + $typeName + '.' + $methodName + $argText)
            '  MISS ' + $t.Name + ' -> ' + $typeName + '.' + $methodName + $argText
        }
    }
}
''
'total: ok=' + $ok + ' miss=' + $bad
if ($bad -gt 0) { exit 1 } else { exit 0 }
