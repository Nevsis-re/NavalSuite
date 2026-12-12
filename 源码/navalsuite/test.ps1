# 编译并运行 CfgTable 单元测试（纯 .NET，不需要 Unity）
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = '<系统目录>\dotnet\sdk\10.0.401\Roslyn\bincore\csc.dll'
# 用系统自带 .NET Framework 程序集（Unity 的 Mono mscorlib 在桌面 CLR 下会崩溃）
$managed = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$outDir = Join-Path $root 'out'
if (-not [IO.Directory]::Exists($outDir)) { [IO.Directory]::CreateDirectory($outDir) | Out-Null }
$exe = Join-Path $outDir 'CfgTableTests.exe'

$args = @(
    '/nologo', '/target:exe', ('/out:' + $exe), '/nostdlib+', '/langversion:latest',
    ('/r:' + (Join-Path $managed 'mscorlib.dll')),
    ('/r:' + (Join-Path $managed 'System.dll')),
    ('/r:' + (Join-Path $managed 'System.Core.dll')),
    (Join-Path $root 'Core\CfgTable.cs'),
    (Join-Path $root 'tests\CfgTableTests.cs')
)

& dotnet $csc @args
if ($LASTEXITCODE -ne 0) { throw '测试程序编译失败' }

& $exe
exit $LASTEXITCODE
