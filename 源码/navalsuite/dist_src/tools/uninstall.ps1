# ============================================================
#  NavalSuite 卸载脚本
#  ------------------------------------------------------------
#  - 所有路径都相对游戏目录，由使用者填入（也可以交互输入），
#    脚本里不写死任何电脑上的路径。
#  - 只动插件与插件装进游戏目录的文件，不动游戏本体；
#    本套件从未修改 Assembly-CSharp.dll。
#  - 插件 dll 若在安装时备份过（*.orig_navalsuite），会还原成旧文件；
#    本地化写进 parts.csv 的行会从 parts.csv.orig_navalsuite 还原。
#
#  用法：
#    卸载.bat（双击，按提示输入游戏目录）
#    卸载.bat "<游戏目录>"
#    powershell -NoProfile -ExecutionPolicy Bypass -File tools\uninstall.ps1 -GameDir "<游戏目录>" [-PurgeConfig] [-Yes]
# ============================================================
param(
    [string]$GameDir = '',
    [switch]$PurgeConfig,
    [switch]$Yes
)

$ErrorActionPreference = 'Stop'

function Say([string]$m) { Write-Host $m }
function Die([string]$m) { Write-Host ('错误：' + $m); exit 1 }
function Norm([string]$p) {
    if (-not $p) { return '' }
    $p = $p.Trim().Trim('"')
    if ($p.StartsWith('~')) { $p = $HOME + $p.Substring(1) }
    return $p.TrimEnd('\')
}
function Ask-GameDir {
    Say '请把游戏根目录（包含 NavalArt.exe 的那一层）粘贴进来。'
    for ($i = 0; $i -lt 5; $i++) {
        Say ''
        $p = Norm (Read-Host '游戏目录（直接回车退出）')
        if ($p -eq '') { return '' }
        if (Test-Path (Join-Path $p 'NavalArt.exe')) { return $p }
        Say ('  这个目录里没有 NavalArt.exe：' + $p)
    }
    return ''
}

$game = Norm $GameDir
if (-not $game -or -not (Test-Path (Join-Path $game 'NavalArt.exe'))) { $game = Ask-GameDir }
if (-not $game) { Die '未提供有效的游戏目录，卸载中止。' }
Say ('游戏目录: ' + $game)

if (Get-Process -Name NavalArt -ErrorAction SilentlyContinue) {
    Die '检测到 NavalArt.exe 正在运行，请先完全退出游戏再卸载。'
}

if (-not $Yes) {
    Say ''
    Say '将删除：'
    Say '  BepInEx\plugins\suilt.*.dll（NavalSuite 8 个 + RgbLight 1 个）'
    Say '  BepInEx\plugins\FarEngagement.dll'
    Say '  游戏目录里的 editor.ps1、配置表编辑器.cmd、tools\split_part_data.ps1、tools\export_mod_parts.ps1'
    if ($PurgeConfig) { Say '  BepInEx\config\NavalSuite（-PurgeConfig：连配置表一起删）' } else { Say '  配置表 BepInEx\config\NavalSuite 会保留' }
    Say ''
    $a = Read-Host '确认卸载？输入 y 回车继续（其它任意键取消）'
    if ($a -ne 'y' -and $a -ne 'Y') { Say '已取消。'; exit 0 }
}

$plugins = Join-Path $game 'BepInEx\plugins'
$managed = Join-Path $game 'NavalArt_Data\Managed'

# 1) 还原 / 删除插件 dll
$removed = 0
if (Test-Path $plugins) {
    $targets = @(Get-ChildItem $plugins -Filter 'suilt.*.dll' -File -ErrorAction SilentlyContinue)
    foreach ($f in $targets) {
        $bak = $f.FullName + '.orig_navalsuite'
        if (Test-Path $bak) {
            Copy-Item $bak $f.FullName -Force
            Remove-Item $bak -Force
            Say ('  已还原: ' + $f.Name)
        } else {
            Remove-Item $f.FullName -Force
            Say ('  已删除: ' + $f.Name)
        }
        $removed++
    }
    $far = Join-Path $plugins 'FarEngagement.dll'
    $farBak = $far + '.orig_navalsuite'
    if (Test-Path $farBak) { Copy-Item $farBak $far -Force; Remove-Item $farBak -Force; Say '  已还原: FarEngagement.dll' }
    elseif (Test-Path $far) { Remove-Item $far -Force; Say '  已删除: FarEngagement.dll' }
}

# 2) 编辑器相关文件
foreach ($p in @(
    (Join-Path $game 'editor.ps1'),
    (Join-Path $game '配置表编辑器.cmd'),
    (Join-Path $game 'tools\split_part_data.ps1'),
    (Join-Path $game 'tools\export_mod_parts.ps1')
)) {
    if (Test-Path $p) { Remove-Item $p -Force; Say ('  已删除: ' + $p.Substring($game.Length + 1)) }
}

# 3) parts.csv 本地化回退
$csv = Join-Path $game 'NavalArt_Data\Localization\parts.csv'
$csvBak = $csv + '.orig_navalsuite'
if (Test-Path $csvBak) {
    Copy-Item $csvBak $csv -Force
    Remove-Item $csvBak -Force
    Say '  已还原: parts.csv（本地化追加的行）'
}

# 4) 配置表
$cfg = Join-Path $game 'BepInEx\config\NavalSuite'
if ($PurgeConfig) {
    if (Test-Path $cfg) { Remove-Item $cfg -Recurse -Force; Say '  已删除配置表: BepInEx\config\NavalSuite' }
} else {
    Say '  保留配置表: BepInEx\config\NavalSuite（要一起删就加 -PurgeConfig）'
}

# 5) 说明
if (Test-Path (Join-Path $game 'BepInEx\_installed_by_navalsuite.txt')) {
    Say ''
    Say 'BepInEx 是本套件安装时自动装的，可能还有其它 mod 在用，因此保留。'
    Say '要彻底移除 BepInEx：删除游戏目录下的 BepInEx 文件夹、winhttp.dll、'
    Say 'doorstop_config.ini 和 .doorstop_version。'
}

Say ''
Say ('卸载完成。共处理插件 dll ' + $removed + ' 个；游戏本体未被修改。')
exit 0
