# 打包 NavalSuite 测试包（只带原版零件数据，不带 MOD 零件数据）
# 本版本起**不再打包游戏程序集**：9 个插件 dll（NavalSuite 8 个 + 独立灯效插件 1 个）全部用 Harmony 在运行时注入原版 Assembly-CSharp。
# 用法: powershell -NoProfile -ExecutionPolicy Bypass -File pack_test_package.ps1
param(
    [string]$Root = '',
    [string]$Work = ''
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent }
if (-not $Work) { $Work = Join-Path $Root '源码' }
$ver = 'V1.0-nevsis(34)'
$name = "NavalSuite_测试包_$ver"
$dist = Join-Path $Root '发行\dist'
$out = Join-Path $dist $name
$zip = Join-Path $dist "$name.zip"
$old = Join-Path $dist "$name.old"
$srcPack = Join-Path $Work 'navalsuite\dist_src'   # 模板来源（bat / add-l10n / l10n-lines 等）

$pluginDir = Join-Path $Work 'navalsuite\out'
$far = Join-Path $Root '参考\fa18_demo\old_version_backup\FarEngagement.dll'

if (-not (Test-Path $pluginDir)) { throw "缺少插件输出目录: $pluginDir" }
$pluginDlls = @(Get-ChildItem $pluginDir -Filter 'suilt.NavalSuite*.dll' -File)
if ($pluginDlls.Count -ne 8) { throw ("插件 dll 数量不对（应为 8 个，实际 " + $pluginDlls.Count + "）：" + $pluginDir) }
$rgbDir = Join-Path $Work 'suilt_rgb\out'
$rgbDlls = @()
if (Test-Path $rgbDir) { $rgbDlls = @(Get-ChildItem $rgbDir -Filter 'suilt.RgbLight*.dll' -File) }
if ($rgbDlls.Count -ne 1) { throw ("缺少独立灯效插件 dll（应 1 个，实际 " + $rgbDlls.Count + "）：" + $rgbDir) }

# 1) 重新导出「只含原版」配置
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Root '工具\tools\split_part_data.ps1') | Out-Null
$vanillaCfg = Join-Path $dist '_vanilla-config\NavalSuite'
if (-not (Test-Path $vanillaCfg)) { throw "原版配置副本不存在: $vanillaCfg" }

# 2) 旧包留档
if (Test-Path $out) { if (Test-Path $old) { Remove-Item $old -Recurse -Force }; Move-Item $out $old }
if (Test-Path $zip) { Move-Item $zip ($zip + '.old') -Force }
New-Item -ItemType Directory -Force -Path $out | Out-Null

# 3) 目录骨架
foreach ($d in @('BepInEx\plugins', 'config-example\NavalSuite', 'tools', 'editor\tools')) {
    New-Item -ItemType Directory -Force -Path (Join-Path $out $d) | Out-Null
}

foreach ($dll in $pluginDlls) {
    Copy-Item $dll.FullName (Join-Path $out ('BepInEx\plugins\' + $dll.Name)) -Force
}
foreach ($dll in $rgbDlls) {
    Copy-Item $dll.FullName (Join-Path $out ('BepInEx\plugins\' + $dll.Name)) -Force
}
if (Test-Path $far) { Copy-Item $far (Join-Path $out 'BepInEx\plugins\FarEngagement.dll') -Force }
Copy-Item (Join-Path $vanillaCfg '*.txt') (Join-Path $out 'config-example\NavalSuite') -Force

# 4) 安装脚本（模板已改成不替换游戏程序集、按 suilt.NavalSuite*.dll 安装）
$inst = Join-Path $Root '工具\tools\install_template.ps1'
if (-not (Test-Path $inst)) { throw "找不到安装脚本模板: $inst" }
$txt = [IO.File]::ReadAllText($inst, [Text.Encoding]::UTF8)
[IO.File]::WriteAllText((Join-Path $out 'tools\install.ps1'), $txt, (New-Object Text.UTF8Encoding($true)))
$uninst = Join-Path $Work 'navalsuite\dist_src\tools\uninstall.ps1'
if (-not (Test-Path $uninst)) { throw "找不到卸载脚本模板: $uninst" }
$utxt = [IO.File]::ReadAllText($uninst, [Text.Encoding]::UTF8)
[IO.File]::WriteAllText((Join-Path $out 'tools\uninstall.ps1'), $utxt, (New-Object Text.UTF8Encoding($true)))

foreach ($f in @('add-l10n.ps1', 'l10n-lines.txt')) {
    $src = Join-Path $srcPack "tools\$f"
    if (Test-Path $src) { Copy-Item $src (Join-Path $out "tools\$f") -Force }
}
Copy-Item (Join-Path $Root '工具\tools\split_part_data.ps1') (Join-Path $out 'tools\split_part_data.ps1') -Force
if (Test-Path (Join-Path $Root '工具\tools\export_mod_parts.ps1')) {
    Copy-Item (Join-Path $Root '工具\tools\export_mod_parts.ps1') (Join-Path $out 'tools\export_mod_parts.ps1') -Force
}

# 配置表编辑器（随游戏目录走：editor.ps1 + 配置表编辑器.cmd + tools）
$editorSrc = Join-Path $Work 'navalsuite\editor.ps1'
if (Test-Path $editorSrc) { Copy-Item $editorSrc (Join-Path $out 'editor\editor.ps1') -Force }
$editorCmd = Join-Path $Work 'navalsuite\payload_editor\配置表编辑器.cmd'
if (Test-Path $editorCmd) { Copy-Item $editorCmd (Join-Path $out 'editor\配置表编辑器.cmd') -Force }
if (Test-Path (Join-Path $out 'tools\split_part_data.ps1')) {
    Copy-Item (Join-Path $out 'tools\split_part_data.ps1') (Join-Path $out 'editor\tools\split_part_data.ps1') -Force
}
if (Test-Path (Join-Path $out 'tools\export_mod_parts.ps1')) {
    Copy-Item (Join-Path $out 'tools\export_mod_parts.ps1') (Join-Path $out 'editor\tools\export_mod_parts.ps1') -Force
}

foreach ($f in @('install.bat', 'uninstall.bat', '安装.bat', '卸载.bat')) {
    $src = Join-Path $srcPack $f
    if (Test-Path $src) { Copy-Item $src (Join-Path $out $f) -Force }
}

# 5) 文档
$note = @"

## 本次打包（$((Get-Date).ToString('yyyy-MM-dd HH:mm'))）

- 只包含**原版零件数据**：`config-example\NavalSuite\` 里的配置由 `tools\split_part_data.ps1` 过滤，
  已去掉所有 MOD 零件覆盖行（weapons.txt 53 行、radars.txt 136 行）与 MOD 零件清单。
- **不再打包游戏程序集**：以前 `gamepatch\Assembly-CSharp.dll` 那种做法取消。本包只有插件，
  所有功能（视野/雷达门控、2992 模具、机种图标、火箭/导弹投放、挂点收集等）全部由 Harmony
  在运行时注入原版 Assembly-CSharp，所以换游戏小版本、给不同插件单独发版都不必再带游戏源码。
- 插件拆成 9 个程序集（文件名即程序集名，全部放在 `BepInEx\plugins\`）：
  `suilt.NavalSuite.dll`（入口）、`.Core.dll`、`.Radar.dll`、`.Weapons.dll`、`.Air.dll`、
  `.Builder.dll`、`.Tactics.dll`、`.Perf.dll`；以及独立插件 `suilt.RgbLight.dll`（灯射线光效 + RGB 灯块 2991，1.0.0 版）。强相关功能在同一 dll，弱相关分到不同 dll。
- 安装：双击 `安装.bat` 按提示输入游戏目录，或 `安装.bat "<游戏目录>"`（脚本里没有写死的路径）；
  安装脚本不会替换 `Assembly-CSharp.dll`（若以前装过原生改造版会自动还原原版）。
- 配置表编辑器随包安装到游戏目录：双击游戏目录里的 `配置表编辑器.cmd` 打开。
- 版号规则：`版本号-作者(该作者第几次修改)`，本包为 `$ver`；详见 README 第六十七节。
- 飞机挂载编辑器（游戏内 F8）现在只改**当前这艘舰**已有的飞机；保存舰船时会附带 `<舰名>.navalsuite.xml` 额外存档，并在原版 .sav 的 <ship> 下写一个原版会忽略的 <navalsuite> 标记。
"@
$readme = @"
NavalSuite 测试包 $ver 安装说明
========================================

一、本包不修改游戏程序集
  所有功能都在运行时由插件（Harmony）注入原版 Assembly-CSharp.dll，
  不携带、不替换任何游戏源码或游戏程序集。这样既能给不同插件分别发版，
  也不会因为游戏小版本更新覆盖你的游戏文件。

二、安装
  1. 解压本包（不要解压进游戏目录）。
  2. 双击 安装.bat，按提示输入游戏目录；也可以在命令行执行
     安装.bat "<游戏目录>"（把 <游戏目录> 换成自己电脑上的实际目录）
  3. 安装脚本会：
     - 检测/下载 BepInEx 5.4（已装则跳过）；
     - 把 9 个插件 dll 复制到 <游戏目录>\BepInEx\plugins\；
     - 首次安装时写示例配置（只含原版零件数据）；
     - 安装配置表编辑器到 <游戏目录>\editor\；
     - 若检测到以前装过「原生改造版」Assembly-CSharp.dll，自动还原原版。
  4. 启动游戏，主菜单版本号后应出现 $ver。

三、包内文件
  BepInEx\plugins\suilt.NavalSuite*.dll（8 个程序集：入口 / Core / Radar /
    Weapons / Air / Builder / Tactics / Perf）
  BepInEx\plugins\suilt.RgbLight.dll（独立插件：灯射线光效 + RGB 灯块 2991）
  BepInEx\plugins\FarEngagement.dll（可选，缺席时相关功能自动隐藏）
  config-example\NavalSuite\*.txt（16 个，只含原版零件数据）
  editor\（配置表编辑器 + tools）
  tools\（install.ps1 / uninstall.ps1 / add-l10n.ps1 / split 与 export 脚本）
  安装.bat / 卸载.bat / install.bat / uninstall.bat（全部用相对路径，双击即用）
  README.md（简述：基于什么工具、怎么装、版本规则）
  严正声明.md（修改了什么 / 开放了什么 / 引用了什么 / 统一格式）
  功能介绍.md（新增功能详解）
  docs\完整开发记录.md（逐版开发史与实测数据）

四、版号规则
  版本号格式为「版本号-作者(该作者第几次修改)」，例如 $ver 表示
  0.2.1 版、作者 nevsis、该作者第 3 次修改。换作者时括号内从 (1) 重新计数。
  完整规则（递增约定、需要同步修改的位置）见 README.md 第六十七节。

五、卸载
  双击 卸载.bat 按提示输入游戏目录（或 卸载.bat "<游戏目录>"）。它只删插件与插件生成的配置，
  不动游戏本体；本包从未修改游戏程序集，因此没有需要还原的补丁。

六、声明
  本包不含 NavalArt 游戏源码或游戏程序集，只包含运行时插件与示例配置；
  请在你拥有正版游戏的前提下使用。
"@
[IO.File]::WriteAllText((Join-Path $out '安装说明.txt'), $readme, (New-Object Text.UTF8Encoding($true)))
foreach ($f in @('操作说明.txt', '测试清单.md')) {
    $src = Join-Path $srcPack $f
    if (Test-Path $src) {
        $t = [IO.File]::ReadAllText($src, [Text.Encoding]::UTF8)
        $t = $t.Replace('V0.1-nevsis(1)', $ver)
        [IO.File]::WriteAllText((Join-Path $out $f), $t, (New-Object Text.UTF8Encoding($true)))
    }
}
$chg = Join-Path $srcPack '更新日志.md'
if (Test-Path $chg) {
    $t = [IO.File]::ReadAllText($chg, [Text.Encoding]::UTF8)
    $t = $t.Replace('V0.1-nevsis(1)', $ver)
    [IO.File]::WriteAllText((Join-Path $out '更新日志.md'), $t, (New-Object Text.UTF8Encoding($true)))
}
Add-Content -Path (Join-Path $out '更新日志.md') -Value $note -Encoding UTF8
# 附：fa18 盘点报告与未实现清单（可选阅读）
$docDir = Join-Path $out 'docs'
New-Item -ItemType Directory -Force -Path $docDir | Out-Null
# 脱敏：包内文档不得出现开发者本机路径
# 脱敏：包内文本不得出现开发者本机路径（大小写不敏感，兼容 JSON 里的双反斜杠）
$pathPatterns = @(
    @('(?i)E:\\{1,2}fuck\\{1,2}NavalArt', '<项目根>'),
    @('(?i)E:\\{1,2}file\\{1,2}deepseek-harness', '<开发工作区>'),
    @('(?i)E:\\{1,2}file\\{1,2}deepseek-harness\\{1,2}default-workspace', '<开发工作区>'),
    @('(?i)E:\\{1,2}NavalArt\.ZeiGames', '<游戏目录>'),
    @('(?i)E:\\{1,2}navalart', '<旧项目根>'),
    @('(?i)E:\\{1,2}DeepseekHarness', '<工具目录>'),
    @('(?i)E:\\{1,2}fuck', '<本地目录>'),
    @('(?i)C:\\{1,2}Users\\{1,2}Administrator', '<用户目录>'),
    @('(?i)E:\\{1,2}Blender', '<本地目录>'),
    @('(?i)E:\\{1,2}Download', '<本地目录>'),
    @('(?i)D:\\{1,2}Steam', '<本地目录>'),
    @('(?i)C:\\{1,2}Program Files( \(x86\))?', '<系统目录>')
)
function Clean-Text([string]$Text) {
    foreach ($pair in $pathPatterns) { $Text = [regex]::Replace($Text, $pair[0], $pair[1]) }
    return $Text
}
function Write-Sanitized([string]$Source, [string]$Dest) {
    if (-not (Test-Path $Source)) { return }
    $text = [IO.File]::ReadAllText($Source, [Text.Encoding]::UTF8)
    $text = Clean-Text $text
    [IO.File]::WriteAllText($Dest, $text, (New-Object Text.UTF8Encoding($true)))
}

$fa18 = Join-Path $Root '数据\fa18_logic_report.md'
Write-Sanitized $fa18 (Join-Path $docDir 'fa18_logic_report.md')
$todo = Join-Path $Root '数据\尚未实现功能.md'
Write-Sanitized $todo (Join-Path $docDir '尚未实现功能.md')
# 随包三份文本（README / 严正声明 / 功能介绍）+ 完整开发记录
$relDir = Join-Path $Root '发行\release'
if (-not (Test-Path $relDir)) { throw "缺少随包文档目录: $relDir" }
foreach ($doc in @('README.md', '严正声明.md', '功能介绍.md')) {
    $src = Join-Path $relDir $doc
    if (-not (Test-Path $src)) { throw "缺少随包文档: $src" }
    Write-Sanitized $src (Join-Path $out $doc)
}
$devLog = Join-Path $Root '文档\README_开发记录.md'
Write-Sanitized $devLog (Join-Path $docDir '完整开发记录.md')

# 6) 压缩
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip -Force
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
"打包完成: $zip"
"大小: $((Get-Item $zip).Length) 字节"
"SHA256: $hash"
"配置(原版): $( (Get-ChildItem (Join-Path $out 'config-example\NavalSuite')).Count ) 个 txt"
