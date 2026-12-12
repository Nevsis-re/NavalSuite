# Build and run the offline table generator (pure .NET, no Unity required).
# The generated files are produced inside the workspace staging dir and then copied
# into the game config dir by PowerShell (the exe itself cannot write outside the
# workspace under the DSH file sandbox).
# Usage: tablegen.ps1 [-Dir <config dir>]
param(
    [string] $Dir = '<游戏目录>\BepInEx\config\NavalSuite'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = '<系统目录>\dotnet\sdk\10.0.401\Roslyn\bincore\csc.dll'
$managed = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$outDir = Join-Path $root 'out'
if (-not [IO.Directory]::Exists($outDir)) { [IO.Directory]::CreateDirectory($outDir) | Out-Null }
$exe = Join-Path $outDir 'TableGen.exe'
$stage = Join-Path $outDir 'tables'
if (-not [IO.Directory]::Exists($stage)) { [IO.Directory]::CreateDirectory($stage) | Out-Null }

$args = @(
    '/nologo', '/target:exe', ('/out:' + $exe), '/nostdlib+', '/langversion:latest',
    ('/r:' + (Join-Path $managed 'mscorlib.dll')),
    ('/r:' + (Join-Path $managed 'System.dll')),
    ('/r:' + (Join-Path $managed 'System.Core.dll')),
    (Join-Path $root 'Core\CfgTable.cs'),
    (Join-Path $root 'Core\Tables.cs'),
    (Join-Path $root 'tools\TableGen.cs')
)

& dotnet $csc @args
if ($LASTEXITCODE -ne 0) { throw 'TableGen build failed' }

& $exe $stage
if ($LASTEXITCODE -ne 0) { throw 'TableGen run failed' }

if (-not [IO.Directory]::Exists($Dir)) { [IO.Directory]::CreateDirectory($Dir) | Out-Null }

$copied = 0
$kept = 0
Get-ChildItem $stage -Filter *.txt | ForEach-Object {
    $dst = Join-Path $Dir $_.Name
    if (Test-Path $dst) {
        $kept++
    } else {
        Copy-Item $_.FullName $dst
        $copied++
    }
}

Write-Host ("target: " + $Dir + "  new=" + $copied + "  existing=" + $kept)
exit 0
