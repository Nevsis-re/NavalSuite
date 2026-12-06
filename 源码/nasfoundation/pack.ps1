param(
    [string]$OutRoot = '',
    [string]$Version = '1.2.0',
[string]$LauncherVersion = 'V1.0-nevsis(10)'
)

$ErrorActionPreference = 'Stop'
$ws = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)  # default-workspace
$root = Join-Path $ws 'nasfoundation'
$modsSrc = Join-Path $root 'mods'
$naSRoot = Split-Path $ws -Parent
if (-not $OutRoot) { $OutRoot = Join-Path $naSRoot '发行\dist\NaSFoundation_packages' }
$stage = Join-Path $root '_pack'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null
if (-not (Test-Path $OutRoot)) { New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null }

function New-Zip([string]$srcDir, [string]$zipPath) {
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path (Join-Path $srcDir '*') -DestinationPath $zipPath -CompressionLevel Optimal
}

# ---------- 1. 框架包 ----------
$dir = Join-Path $stage 'framework'
New-Item -ItemType Directory -Force -Path (Join-Path $dir 'BepInEx\plugins') | Out-Null
Copy-Item (Join-Path $root 'out\NaSFoundation.dll') (Join-Path $dir 'BepInEx\plugins\NaSFoundation.dll') -Force
Copy-Item (Join-Path $root 'README.md') (Join-Path $dir 'README.md') -Force
# 随包三份文本（README / 严正声明 / 功能介绍）
$relDocs = Join-Path $naSRoot '发行\release'
if (Test-Path $relDocs) {
    foreach ($doc in @('README.md', '严正声明.md', '功能介绍.md')) {
        $dp = Join-Path $relDocs $doc
        if (Test-Path $dp) { Copy-Item $dp (Join-Path $dir $doc) -Force }
    }
}
# fa18 演示 mod（游戏自带 .namod + NaS 隔离加载器）一起打进套件
$fa18 = Join-Path $root 'extras\fa18'
if (Test-Path $fa18) {
    New-Item -ItemType Directory -Force -Path (Join-Path $dir 'BepInEx\NaSMods\fa18.lock') | Out-Null
    Copy-Item (Join-Path $fa18 'BepInEx\NaSMods\fa18.lock\*') (Join-Path $dir 'BepInEx\NaSMods\fa18.lock') -Force
    New-Item -ItemType Directory -Force -Path (Join-Path $dir 'NavalArt_Data\Mods\fa18final') | Out-Null
    Copy-Item (Join-Path $fa18 'NavalArt_Data\Mods\fa18final\*') (Join-Path $dir 'NavalArt_Data\Mods\fa18final') -Force
    # 单独一个可被启动器「安装 ZIP」识别的 NaS 侧包
    $fz = Join-Path (Join-Path $OutRoot 'mods') 'fa18.lock_1.0.0.zip'
    if (Test-Path $fz) { Remove-Item $fz -Force }
    Compress-Archive -Path (Join-Path $fa18 'BepInEx\NaSMods\fa18.lock\*') -DestinationPath $fz -CompressionLevel Optimal
    "fa18 -> $fz ($((Get-Item $fz).Length) bytes)"
}
New-Item -ItemType Directory -Force -Path (Join-Path $dir 'BepInEx\NaSDev\ui') | Out-Null
Copy-Item (Join-Path $root 'ui\*') (Join-Path $dir 'BepInEx\NaSDev\ui') -Force
$install = @"
NaSFoundation mod 框架 $Version 安装说明
==========================================

一、前置
  1. 已安装 BepInEx 5.4.23.6 x64（bepinex 未装时请用 NaSLauncher 的「自动下载并安装 BepInEx」，
     或手动把 BepInEx 解压到游戏根目录）。
  2. 游戏为 NavalArt（Unity 2021.3.14f1c1）。

二、安装
  把本压缩包里的 BepInEx 目录整个覆盖到游戏根目录：
     BepInEx\plugins\NaSFoundation.dll
  然后解压各 mod 的 zip 到：
     BepInEx\NaSMods\<mod 文件夹>\
  也可以把 mod 的 zip 直接拖到 NaSLauncher 的「安装 ZIP…」里。

三、启动与日志
  启动游戏，BepInEx 日志（BepInEx\LogOutput.log）里应出现：
     [NaSFoundation] 扫描到 N 个 mod
     [NaSFoundation] 加载完成：成功 N / 跳过 0 / 共 N
  启动器「工具 / 设置」里可一键打开日志。

四、卸载
  删除 BepInEx\plugins\NaSFoundation.dll 与 BepInEx\NaSMods 下对应文件夹即可。
  本套件不修改游戏程序集（Assembly-CSharp.dll 保持原版）。

七、内置的 fa18 演示 mod（可选）
  套件里带了两份文件，解压到游戏根目录即可启用（不需要单独下载 fa18 演示包）：
     BepInEx\NaSMods\fa18.lock\        （NaS 侧的隔离加载器）
     NavalArt_Data\Mods\fa18final\     （游戏自带的 .namod 与配置）
  也可以只把 mods\fa18.lock_1.0.0.zip 拖进启动器「安装 ZIP…」装 NaS 侧，
  再把 NavalArt_Data\Mods\fa18final 整个复制到游戏目录（游戏 mod 只能放这里）。
  不用时删掉这两个目录即可，不影响其它 mod。

五、声明
  本套件不包含、不分发游戏源码或游戏程序集；所有修改都在运行时通过 Harmony 完成。
  详见 README.md 开头的发行声明。

六、版本
  框架 $Version；每个 mod 的版本号写在各自的 mod.info 里，独立计数，启动器会逐行显示。
"@
[IO.File]::WriteAllText((Join-Path $dir '安装说明.txt'), $install, (New-Object Text.UTF8Encoding($true)))
$frameworkZip = Join-Path $OutRoot ("NaSFoundation_{0}.zip" -f $Version)
New-Zip $dir $frameworkZip
"framework -> $frameworkZip ($((Get-Item $frameworkZip).Length) bytes)"

# ---------- 2. 各 mod 单独包 ----------
$modZips = @()
foreach ($m in Get-ChildItem $modsSrc -Directory | Sort-Object Name) {
    $ini = Get-Content (Join-Path $m.FullName 'mod.info') -Encoding UTF8
    $ver = ($ini | Where-Object { $_ -match '^\s*version\s*=' } | Select-Object -First 1) -replace '^\s*version\s*=\s*', ''
    $id = ($ini | Where-Object { $_ -match '^\s*id\s*=' } | Select-Object -First 1) -replace '^\s*id\s*=\s*', ''
    $d = Join-Path $stage ('mod_' + $m.Name)
    New-Item -ItemType Directory -Force -Path $d | Out-Null
    Copy-Item $m.FullName (Join-Path $d $m.Name) -Recurse -Force
    $zip = Join-Path (Join-Path $OutRoot 'mods') ("{0}_{1}.zip" -f $m.Name, $ver.Trim())
    if (-not (Test-Path (Join-Path $OutRoot 'mods'))) { New-Item -ItemType Directory -Force -Path (Join-Path $OutRoot 'mods') | Out-Null }
    New-Zip $d $zip
    $modZips += $zip
    "mod $id $ver -> $zip ($((Get-Item $zip).Length) bytes)"
}

# ---------- 3. 启动器包 ----------
$dir = Join-Path $stage 'launcher'
New-Item -ItemType Directory -Force -Path $dir | Out-Null
Copy-Item (Join-Path $root 'out\NaSLauncher.exe') (Join-Path $dir 'NaSLauncher.exe') -Force
$launcherReadme = @"
NaSLauncher 启动器 $LauncherVersion（独立打包）
=======================================

一、运行
  把 NaSLauncher.exe 放在任意目录（推荐游戏根目录），双击运行；
  首次运行会自动尝试找到游戏目录，找不到时点「浏览…」选择 NavalArt.exe 所在目录。

二、功能
  · Mod / 插件：列出 BepInEx\NaSMods 与 BepInEx\plugins 的全部 mod，
    逐个显示名称/ID/版本/状态/作者，一键启用或禁用；
  · 安装 ZIP：含 mod.info 的包自动装进 BepInEx\NaSMods，
    只有 dll 的包装进 BepInEx\plugins；
  · 游戏 Mod 校验：检查 NavalArt_Data\Mods 下的文件夹名与 .namod 名是否一致，
    不一致时游戏会找不到 mod，可一键修正文件夹名；
  · 创意工坊：填写 NavalArt 的 Steam AppID 后可在浏览器打开工坊页，
    或扫描本机 Steam 库里已订阅的工坊内容；
  · 开发库：把 BepInEx / Harmony / MonoMod / Cecil / Unity 基础模块 / Newtonsoft.Json /
    NaSFoundation API 一键装到 BepInEx\NaSDev\refs，生成 refs.txt / devlibs.txt；
    一键生成可编译的 mod 模板工程（mod.info + MyMod.cs + build.ps1）；
  · 工具：自动下载并安装 BepInEx（地址可编辑）、打开 ModTool、打开日志/配置目录、
    校验并还原游戏程序集、启动游戏。

三、配置
  同目录的 NaSLauncher.ini 保存游戏目录、AppID 与 BepInEx 下载地址，可手工编辑。

四、版本
  启动器 $LauncherVersion（独立计数），框架 $Version；每个 mod 的版本在该 mod 的 mod.info 里，同样独立计数。
  命名规则统一为 V<版本号>-<作者>(<该作者第几次修改>)，例如 V0.1-nevsis(1) = 0.1 版、作者 nevsis、第 1 次修改。
"@
[IO.File]::WriteAllText((Join-Path $dir '启动器说明.txt'), $launcherReadme, (New-Object Text.UTF8Encoding($true)))
if ($relDocs -and (Test-Path $relDocs)) {
    foreach ($doc in @('README.md', '严正声明.md', '功能介绍.md')) {
        $dp = Join-Path $relDocs $doc
        if (Test-Path $dp) { Copy-Item $dp (Join-Path $dir $doc) -Force }
    }
}
$launcherZip = Join-Path $OutRoot ("NaSLauncher_{0}.zip" -f $LauncherVersion)
New-Zip $dir $launcherZip
"launcher -> $launcherZip ($((Get-Item $launcherZip).Length) bytes)"

# ---------- 4. 大包 ----------
$dir = Join-Path $stage 'bundle'
New-Item -ItemType Directory -Force -Path (Join-Path $dir 'BepInEx\plugins') | Out-Null
Copy-Item (Join-Path $root 'out\NaSFoundation.dll') (Join-Path $dir 'BepInEx\plugins\NaSFoundation.dll') -Force
Copy-Item $modsSrc (Join-Path $dir 'BepInEx\NaSMods') -Recurse -Force
New-Item -ItemType Directory -Force -Path (Join-Path $dir 'BepInEx\NaSDev\ui') | Out-Null
Copy-Item (Join-Path $root 'ui\*') (Join-Path $dir 'BepInEx\NaSDev\ui') -Force
Copy-Item (Join-Path $root 'out\NaSLauncher.exe') (Join-Path $dir 'NaSLauncher.exe') -Force
Copy-Item (Join-Path $root 'README.md') (Join-Path $dir 'README.md') -Force
# fa18 演示 mod（游戏自带 .namod + NaS 隔离加载器）一起打进套件
$fa18 = Join-Path $root 'extras\fa18'
if (Test-Path $fa18) {
    New-Item -ItemType Directory -Force -Path (Join-Path $dir 'BepInEx\NaSMods\fa18.lock') | Out-Null
    Copy-Item (Join-Path $fa18 'BepInEx\NaSMods\fa18.lock\*') (Join-Path $dir 'BepInEx\NaSMods\fa18.lock') -Force
    New-Item -ItemType Directory -Force -Path (Join-Path $dir 'NavalArt_Data\Mods\fa18final') | Out-Null
    Copy-Item (Join-Path $fa18 'NavalArt_Data\Mods\fa18final\*') (Join-Path $dir 'NavalArt_Data\Mods\fa18final') -Force
    # 单独一个可被启动器「安装 ZIP」识别的 NaS 侧包
    $fz = Join-Path (Join-Path $OutRoot 'mods') 'fa18.lock_1.0.0.zip'
    if (Test-Path $fz) { Remove-Item $fz -Force }
    Compress-Archive -Path (Join-Path $fa18 'BepInEx\NaSMods\fa18.lock\*') -DestinationPath $fz -CompressionLevel Optimal
    "fa18 -> $fz ($((Get-Item $fz).Length) bytes)"
}
Copy-Item (Join-Path $dir 'README.md') (Join-Path $dir '声明与说明.md') -Force
if ($relDocs -and (Test-Path $relDocs)) {
    foreach ($doc in @('README.md', '严正声明.md', '功能介绍.md')) {
        $dp = Join-Path $relDocs $doc
        if (Test-Path $dp) { Copy-Item $dp (Join-Path $dir $doc) -Force }
    }
}
[IO.File]::WriteAllText((Join-Path $dir '安装说明.txt'), $install, (New-Object Text.UTF8Encoding($true)))
[IO.File]::WriteAllText((Join-Path $dir '启动器说明.txt'), $launcherReadme, (New-Object Text.UTF8Encoding($true)))
$bundleZip = Join-Path $OutRoot ("NaSFoundation_套件_V{0}.zip" -f $Version)
New-Zip $dir $bundleZip
"bundle -> $bundleZip ($((Get-Item $bundleZip).Length) bytes)"

# ---------- 5. SHA256 ----------
$files = @()
$files += Get-Item $frameworkZip
$files += Get-Item $launcherZip
$files += Get-Item $bundleZip
$files += Get-ChildItem (Join-Path $OutRoot 'mods') -Filter '*.zip' | Sort-Object Name
$files += Get-Item (Join-Path $root 'out\NaSFoundation.dll')
$files += Get-Item (Join-Path $root 'out\NaSLauncher.exe')
$lines = @('# NaSFoundation ' + $Version + ' 发行清单（SHA256）；启动器 ' + $LauncherVersion, '')
foreach ($f in $files) {
    $h = (Get-FileHash $f.FullName -Algorithm SHA256).Hash
    $lines += ('{0}  {1,10}  {2}' -f $h, $f.Length, $f.FullName)
}
[IO.File]::WriteAllLines((Join-Path $OutRoot 'SHA256.txt'), $lines, (New-Object Text.UTF8Encoding($true)))
"sha -> $(Join-Path $OutRoot 'SHA256.txt')"
Remove-Item $stage -Recurse -Force
"DONE"
