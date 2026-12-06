# Restore NavelSuite's patched Assembly-CSharp.dll after FA18 demo's 安装.bat overwrote it.
# The demo only needs its own NAModToolCore.dll (kept as is); its ACS differs by one line
# which our build already contains (NavalDemoCompat.EnsureDemoSystems).
param(
    [string] $Managed = '<游戏目录>\NavalArt_Data\Managed',
    [string] $OurAcs  = '<项目根>\反编译参考\acsharp_new\Assembly-CSharp.dll'
)

$ErrorActionPreference = 'Stop'
$target = Join-Path $Managed 'Assembly-CSharp.dll'

if (-not (Test-Path $OurAcs)) {
    Write-Host "[x] 找不到我们编译的 Assembly-CSharp.dll: $OurAcs"
    Write-Host "    请先在 acsharp_new 里重新编译，或从测试包 gamepatch 目录取。"
    exit 1
}

$ourLen = (Get-Item $OurAcs).Length
$curLen = if (Test-Path $target) { (Get-Item $target).Length } else { 0 }

if ($curLen -eq $ourLen) {
    Write-Host "[=] 当前游戏 DLL 已经是我们这版（$ourLen 字节），无需修复。"
    exit 0
}

$backup = Join-Path $Managed ('Assembly-CSharp.dll.demo_overwritten_' + (Get-Date -Format 'yyyyMMdd_HHmmss') + '.bak')
if (Test-Path $target) {
    Copy-Item $target $backup -Force
    Write-Host ("[+] 已备份当前 DLL -> " + $backup)
}

Copy-Item $OurAcs $target -Force
Write-Host ("[+] 已恢复我们的 Assembly-CSharp.dll（" + $ourLen + " 字节）")
Write-Host "[i] NAModToolCore.dll 保持 demo 版不动（demo 的雷达锁定/空基导弹靠它）。"
Write-Host "[i] 进游戏后 BepInEx 日志应出现：[Ammo] 检测到 demo 插件（NAModToolCore）"
Write-Host "    以及 [NavalSuite] 已引导 demo 雷达锁定系统（PartMissileLockSystem.Ensure）"
