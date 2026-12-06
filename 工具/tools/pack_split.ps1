# 分装打包：启动器 / 框架 / 各插件 / 配置表 / 编辑器 / 可选 fa18 各自独立成包
# 用法: powershell -NoProfile -ExecutionPolicy Bypass -File pack_split.ps1
param(
    [string]$Root = '',
    [string]$Ver = 'V1.0-nevsis(34)',
    [string]$SuiteVer = '1.2.0',
    [string]$LauncherVer = 'V1.0-nevsis(10)'
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent }
$src     = Join-Path $Root '源码'
$dist    = Join-Path $Root '发行\dist'
$rel     = Join-Path $Root '发行\release'
$outRoot = Join-Path $dist '分装'
$stage   = Join-Path $outRoot '_stage'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null
foreach ($d in @('01_启动器', '02_框架', '03_插件', '04_配置表', '05_编辑器', '06_可选_fa18')) {
    New-Item -ItemType Directory -Force -Path (Join-Path $outRoot $d) | Out-Null
}

function New-ZipFrom([string]$dir, [string]$zip) {
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Compress-Archive -Path (Join-Path $dir '*') -DestinationPath $zip -CompressionLevel Optimal
    "  {0,-46} {1,9:N0} B" -f (Split-Path $zip -Leaf), (Get-Item $zip).Length
}
function CopyDocs([string]$to) {
    if (-not (Test-Path $rel)) { return }
    foreach ($doc in @('README.md', '严正声明.md', '功能介绍.md')) {
        $p = Join-Path $rel $doc
        if (Test-Path $p) { Copy-Item $p (Join-Path $to $doc) -Force }
    }
}

# ---------------- 01 启动器 ----------------
$d = Join-Path $stage 'launcher'
New-Item -ItemType Directory -Force -Path $d | Out-Null
Copy-Item (Join-Path $src 'nasfoundation\out\NaSLauncher.exe') (Join-Path $d 'NaSLauncher.exe') -Force
CopyDocs $d
@"
NaSLauncher $LauncherVer
=========================
一个独立程序（NaSLauncher.exe），**不需要安装**：
  1. 双击 NaSLauncher.exe；
  2. 首次运行选择 NavalArt 游戏目录；
  3. 「安装 ZIP…」可安装本目录下 02/03/06 里的任意 zip；
  4. 「工具 / 设置」可打开日志、注入/还原 NaSApi。
它只读写游戏目录下的 BepInEx 与 NavalArt_Data\Mods，不改游戏程序集。
"@ | Set-Content -Path (Join-Path $d '启动器说明.txt') -Encoding UTF8
New-ZipFrom $d (Join-Path $outRoot ("01_启动器\NaSLauncher_{0}.zip" -f $LauncherVer))

# ---------------- 02 框架 ----------------
$d = Join-Path $stage 'framework'
New-Item -ItemType Directory -Force -Path (Join-Path $d 'BepInEx\plugins') | Out-Null
Copy-Item (Join-Path $src 'nasfoundation\out\NaSFoundation.dll') (Join-Path $d 'BepInEx\plugins\NaSFoundation.dll') -Force
Copy-Item (Join-Path $src 'nasfoundation\README.md') (Join-Path $d 'README_NaSFoundation.md') -Force
CopyDocs $d
@"
NaSFoundation $SuiteVer 安装说明
================================
前置：已安装 BepInEx 5.4.23.6 x64（可用 01_启动器 自动下载安装）。
安装：把本包 BepInEx 目录整个覆盖到游戏根目录。
  结果：BepInEx\plugins\NaSFoundation.dll
卸载：删除该 dll 即可。
"@ | Set-Content -Path (Join-Path $d '安装说明.txt') -Encoding UTF8
New-ZipFrom $d (Join-Path $outRoot ("02_框架\NaSFoundation_框架_{0}.zip" -f $SuiteVer))

# ---------------- 03 插件（每个插件独立一个 zip） ----------------
$plugins = @(
    @('navalsuite.base',    'suilt.NavalSuite.Core.dll',    '核心：配置表、Harmony 基础、界面与日志'),
    @('navalsuite.entry',   'suilt.NavalSuite.dll',         '入口：BepInEx 插件入口、模块调度、快捷键'),
    @('navalsuite.radar',   'suilt.NavalSuite.Radar.dll',   '雷达三波段与信息链 HUD'),
    @('navalsuite.weapons', 'suilt.NavalSuite.Weapons.dll', '武器、导弹、弹药与装填'),
    @('navalsuite.air',     'suilt.NavalSuite.Air.dll',     'fa18 集成：AAM 齐射、干扰弹、挂载'),
    @('navalsuite.builder', 'suilt.NavalSuite.Builder.dll', '船坞工具：2992 倒角、画线填充、合批、白模/彩模'),
    @('navalsuite.perf',    'suilt.NavalSuite.Perf.dll',    '性能与画质：帧分解、物理频率、渲染节奏'),
    @('navalsuite.tactics', 'suilt.NavalSuite.Tactics.dll', '僚机与战术视角、通信通道'),
    @('rgblight',           'suilt.RgbLight.dll',           '独立灯效插件（RGB 灯与存读档）')
)
foreach ($p in $plugins) {
    $id = $p[0]; $dll = $p[1]; $desc = $p[2]
    $d = Join-Path $stage ('plugin_' + $id)
    $inner = Join-Path $d ("BepInEx\NaSMods\$id")
    New-Item -ItemType Directory -Force -Path $inner | Out-Null
    Copy-Item (Join-Path $src ("navalsuite\out\$dll")) (Join-Path $inner $dll) -Force -ErrorAction SilentlyContinue
    if (-not (Test-Path (Join-Path $inner $dll))) {
        Copy-Item (Join-Path $src ("suilt_rgb\out\$dll")) (Join-Path $inner $dll) -Force
    }
    $mi = Join-Path $src ("nasfoundation\mods\$id\mod.info")
    if (Test-Path $mi) { Copy-Item $mi (Join-Path $inner 'mod.info') -Force }
    $doc = @"
$id（$desc）
版本：$Ver
安装：把本包 BepInEx 目录覆盖到游戏根目录，或把本 zip 拖进 NaSLauncher 的「安装 ZIP…」。
  结果：BepInEx\NaSMods\$id\$dll
依赖：02_框架（NaSFoundation）；navalsuite.entry 还依赖 navalsuite.base。
卸载：删除 BepInEx\NaSMods\$id 目录即可。
"@
    Set-Content -Path (Join-Path $inner '安装说明.txt') -Value $doc -Encoding UTF8
    New-ZipFrom $d (Join-Path $outRoot ("03_插件\{0}_{1}.zip" -f $id, $Ver))
}

# ---------------- 04 配置表 ----------------
$d = Join-Path $stage 'config'
$cfgOut = Join-Path $d 'config-example\NavalSuite'
New-Item -ItemType Directory -Force -Path $cfgOut | Out-Null
Copy-Item (Join-Path $dist '_vanilla-config\NavalSuite\*.txt') $cfgOut -Force
Set-Content -Path (Join-Path $d '安装说明.txt') -Encoding UTF8 -Value @"
NavalSuite 配置表 $Ver
=======================
把 config-example\NavalSuite 整个复制到：
  <游戏目录>\BepInEx\config\NavalSuite
已存在同名文件会被覆盖，请先备份自己的配置。
配置表只含原版零件（已剔除所有 MOD 零件行），字段注释随行保留。
"@
New-ZipFrom $d (Join-Path $outRoot ("04_配置表\NavalSuite_配置表_{0}.zip" -f $Ver))

# ---------------- 05 编辑器 ----------------
$d = Join-Path $stage 'editor'
New-Item -ItemType Directory -Force -Path (Join-Path $d 'tools') | Out-Null
Copy-Item (Join-Path $src 'navalsuite\editor.ps1') (Join-Path $d 'editor.ps1') -Force
Copy-Item (Join-Path $src 'navalsuite\payload_editor\配置表编辑器.cmd') (Join-Path $d '配置表编辑器.cmd') -Force
Copy-Item (Join-Path $Root '工具\tools\split_part_data.ps1') (Join-Path $d 'tools\split_part_data.ps1') -Force
Copy-Item (Join-Path $Root '工具\tools\export_mod_parts.ps1') (Join-Path $d 'tools\export_mod_parts.ps1') -Force
Set-Content -Path (Join-Path $d '安装说明.txt') -Encoding UTF8 -Value @"
配置表编辑器
============
把本目录整个复制到游戏根目录（或任意位置），双击 配置表编辑器.cmd 即可。
它读写 <游戏目录>\BepInEx\config\NavalSuite 下的 txt；
需要 .NET Framework 4.8 / Windows PowerShell 5.1（Windows 10 自带）。
"@
New-ZipFrom $d (Join-Path $outRoot '05_编辑器\配置表编辑器.zip')

# ---------------- 06 可选 fa18 ----------------
$fa18 = Join-Path $src 'nasfoundation\extras\fa18'
if (Test-Path $fa18) {
    $d = Join-Path $stage 'fa18'
    New-Item -ItemType Directory -Force -Path (Join-Path $d 'BepInEx\NaSMods\fa18.lock') | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $d 'NavalArt_Data\Mods\fa18final') | Out-Null
    Copy-Item (Join-Path $fa18 'BepInEx\NaSMods\fa18.lock\*') (Join-Path $d 'BepInEx\NaSMods\fa18.lock') -Force
    Copy-Item (Join-Path $fa18 'NavalArt_Data\Mods\fa18final\*') (Join-Path $d 'NavalArt_Data\Mods\fa18final') -Force
    Set-Content -Path (Join-Path $d '安装说明.txt') -Encoding UTF8 -Value @"
fa18 演示 mod（作者 tsw，经其授权集成）
=====================================
可选组件：不装也不影响插件本体。
安装：把本包 BepInEx 与 NavalArt_Data 两个目录覆盖到游戏根目录。
  BepInEx\NaSMods\fa18.lock\        （NaS 侧隔离加载器）
  NavalArt_Data\Mods\fa18final\     （游戏自带 .namod 与配置）
"@
    New-ZipFrom $d (Join-Path $outRoot '06_可选_fa18\fa18_演示包.zip')
}

# ---------------- 安装顺序 + 校验 ----------------
$order = @"
NavalSuite 分装 $Ver — 安装顺序
================================
0. 前置：BepInEx 5.4.23.6 x64（01 的启动器可自动装）
1. 01_启动器          解压即用，不写游戏目录
2. 02_框架            覆盖到游戏根目录 → BepInEx\plugins\NaSFoundation.dll
3. 03_插件            按需逐个装（每个 zip 独立）→ 解压到游戏根目录（内含 BepInEx\NaSMods\<id>\）
   最低组合：navalsuite.base + navalsuite.entry
   推荐全装：base + entry + radar + weapons + air + builder + perf + tactics（+ rgblight）
4. 04_配置表          复制 config-example\NavalSuite → BepInEx\config\NavalSuite
5. 05_编辑器          可选，复制到游戏根目录后双击 配置表编辑器.cmd
6. 06_可选_fa18       可选
7. 07_源码            仅供查阅/自行编译，不装进游戏

每个包都可以单独安装、单独卸载，互不覆盖对方文件。
"@
Set-Content -Path (Join-Path $outRoot '安装顺序.txt') -Value $order -Encoding UTF8

$lines = @("NavalSuite 分装 $Ver 校验值", "")
foreach ($f in Get-ChildItem $outRoot -Recurse -File -Filter '*.zip' | Sort-Object FullName) {
    $h = (Get-FileHash $f.FullName -Algorithm SHA256).Hash
    $lines += ("{0}  {1,9:N0} B  {2}" -f $f.FullName.Replace($outRoot + '\', ''), $f.Length, $h)
}
Set-Content -Path (Join-Path $outRoot 'SHA256.txt') -Value $lines -Encoding UTF8

Remove-Item $stage -Recurse -Force
"分装完成 -> $outRoot"
Get-ChildItem $outRoot -Recurse -File | ForEach-Object { "  {0,-58} {1,9:N0} B" -f $_.FullName.Replace($outRoot + '\', ''), $_.Length }
