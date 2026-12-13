# 重新上传 Release 附件：全部用 ASCII 文件名，避免 GitHub 把中文替换成点
param(
    [string]$Repo = 'Nevsis-re/NavalSuite',
    [string]$Tag = 'V1.1-nevsis(35)',
    [string]$Dist = 'E:\fuck\Navalart\发行\dist'
)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$cred = ("protocol=https`nhost=github.com`n`n" | git credential fill) 2>$null
$token = ($cred | Where-Object { $_ -like 'password=*' }) -replace '^password=', ''
if (-not $token) { throw '取不到 GitHub 凭据' }
$h = @{ Authorization = "token $token"; Accept = 'application/vnd.github+json'; 'User-Agent' = 'NavalSuite-Release' }

$rel = Invoke-RestMethod -Headers $h -Uri "https://api.github.com/repos/$Repo/releases/tags/$Tag"
"release id=$($rel.id) 现有附件 $($rel.assets.Count)"

# 1) 全部删除
foreach ($a in $rel.assets) {
    try { Invoke-RestMethod -Method Delete -Headers $h -Uri "https://api.github.com/repos/$Repo/releases/assets/$($a.id)" | Out-Null; "  DEL $($a.name)" }
    catch { "  ERR $($a.name): $($_.Exception.Message)" }
}

# 2) 重新上传（ASCII 名 -> 本地文件）
$map = [ordered]@{
    'NavalSuite_test_package_V1.1-nevsis35.zip'  = "$Dist\NavalSuite_测试包_V1.1-nevsis(35).zip"
    'NavalSuite_source_V1.1-nevsis35.zip'        = "$Dist\分装\07_源码\NavalSuite_源码_V1.1-nevsis(35).zip"
    'NaSFoundation_bundle_1.3.0.zip'            = "$Dist\NaSFoundation_packages\NaSFoundation_套件_V1.3.0.zip"
    'NaSFoundation_framework_1.3.0.zip'          = "$Dist\NaSFoundation_packages\NaSFoundation_1.3.0.zip"
    'NaSLauncher_V1.0-nevsis11.zip'              = "$Dist\NaSFoundation_packages\NaSLauncher_V1.0-nevsis(11).zip"
    'split_01_launcher.zip'                      = "$Dist\分装\01_启动器\NaSLauncher_V1.0-nevsis(11).zip"
    'split_02_framework.zip'                     = "$Dist\分装\02_框架\NaSFoundation_框架_1.3.0.zip"
    'split_03_plugin_navalsuite.base.zip'        = "$Dist\分装\03_插件\navalsuite.base_V1.1-nevsis(35).zip"
    'split_03_plugin_navalsuite.entry.zip'       = "$Dist\分装\03_插件\navalsuite.entry_V1.1-nevsis(35).zip"
    'split_03_plugin_navalsuite.radar.zip'       = "$Dist\分装\03_插件\navalsuite.radar_V1.1-nevsis(35).zip"
    'split_03_plugin_navalsuite.weapons.zip'     = "$Dist\分装\03_插件\navalsuite.weapons_V1.1-nevsis(35).zip"
    'split_03_plugin_navalsuite.air.zip'         = "$Dist\分装\03_插件\navalsuite.air_V1.1-nevsis(35).zip"
    'split_03_plugin_navalsuite.builder.zip'     = "$Dist\分装\03_插件\navalsuite.builder_V1.1-nevsis(35).zip"
    'split_03_plugin_navalsuite.perf.zip'        = "$Dist\分装\03_插件\navalsuite.perf_V1.1-nevsis(35).zip"
    'split_03_plugin_navalsuite.tactics.zip'     = "$Dist\分装\03_插件\navalsuite.tactics_V1.1-nevsis(35).zip"
    'split_03_plugin_rgblight.zip'               = "$Dist\分装\03_插件\rgblight_V1.1-nevsis(35).zip"
    'split_04_configs.zip'                       = "$Dist\分装\04_配置表\NavalSuite_配置表_V1.1-nevsis(35).zip"
    'split_05_config_editor.zip'                 = "$Dist\分装\05_编辑器\配置表编辑器.zip"
    'split_06_fa18_demo.zip'                     = "$Dist\分装\06_可选_fa18\fa18_演示包.zip"
    'SHA256_all_dist.txt'                        = "$Dist\SHA256.txt"
    'SHA256_split.txt'                           = "$Dist\分装\SHA256.txt"
    'SHA256_NaSFoundation.txt'                   = "$Dist\NaSFoundation_packages\SHA256.txt"
}
$ok = 0; $fail = 0
foreach ($k in $map.Keys) {
    $f = $map[$k]
    if (-not (Test-Path $f)) { "  MISS $k <- $f"; $fail++; continue }
    try {
        $r = Invoke-RestMethod -Method Post -Headers $h -ContentType 'application/zip' `
            -Uri "https://uploads.github.com/repos/$Repo/releases/$($rel.id)/assets?name=$k" `
            -InFile $f -TimeoutSec 900
        "  OK  {0}  ({1:N0} B)" -f $k, $r.size; $ok++
    }
    catch { "  ERR {0}: {1}" -f $k, $_.Exception.Message; $fail++ }
}
"上传：成功 $ok，失败 $fail"

# 3) 更新发行说明（文件名改成实际附件名）
$notes = @"
# NavalSuite $Tag

NavalArt 单机增强套件首次公开发布（开源共创，MIT）。

## 下载哪个

| 想做的事 | 下载附件 |
| --- | --- |
| 一次装全（推荐） | ``NavalSuite_test_package_V1.1-nevsis35.zip`` |
| 用启动器管理 | ``NaSFoundation_bundle_1.3.0.zip`` |
| 只要某一部分 | ``split_01_launcher.zip`` / ``split_02_framework.zip`` / ``split_03_plugin_*.zip`` / ``split_04_configs.zip`` / ``split_05_config_editor.zip`` / ``split_06_fa18_demo.zip`` |
| 只想要源码快照 | ``NavalSuite_source_V1.1-nevsis35.zip`` |

安装：解压到任意位置（**不要**解压进游戏目录）→ 双击 ``安装.bat`` → 按提示输入游戏目录。
安装脚本不预设盘符、不查 Steam 注册表；安装前后 ``Assembly-CSharp.dll`` 哈希不变。
卸载：双击 ``卸载.bat``（默认保留配置表，``-PurgeConfig`` 连配置一起删）。

## 本版内容

- 插件 8 个程序集 + 独立灯效插件，框架与启动器，全部走 BepInEx 5 + Harmony 运行时注入
- 雷达三波段与信息链 HUD；fa18 数据链 / AAM 多目标齐射 / 干扰弹（fa18 演示 mod 作者 **tsw**，经授权集成）
- 武器与雷达配置表扩容（340 个武器条目、79 条雷达配置，逐字段中文注释）
- 僚机与战术视角、船坞工具、帧分解与性能调优、配置表编辑器
- 安装脚本全部相对路径；源码已脱敏（无本机盘符、无用户目录）
- 源码注释补全 1,257 条（覆盖 174 个 ``.cs`` 文件）
- 启动器 / 框架 1.3.0：第三方插件隔离安装、拒绝覆盖名单、旧版自动备份、插件冲突检查
- 针对未授权第三方插件 NavalArtAircraftStudio 做沙盒式规避（仅检测，不集成、不修改）

## 校验

``SHA256_all_dist.txt`` / ``SHA256_split.txt`` / ``SHA256_NaSFoundation.txt`` 里是全部附件哈希：

``````powershell
Get-FileHash .\NavalSuite_test_package_V1.1-nevsis35.zip -Algorithm SHA256
``````

## 打赏与反馈

- 打赏（完全自愿，不影响功能）：https://ifdian.net/a/nevsis
- Issue：https://github.com/$Repo/issues ｜ 邮箱：3837544690@qq.com

## 许可与第三方

自有代码与文档 **MIT**。NavalArt © RZEntertainment（本仓库不含游戏本体与程序集）；
fa18 演示 mod © **tsw**（经原作者授权集成）；BepInEx / Harmony / MonoMod / ReShade 各自许可。
"@
$patch = @{ body = $notes } | ConvertTo-Json -Depth 3
Invoke-RestMethod -Method Patch -Headers $h -Uri "https://api.github.com/repos/$Repo/releases/$($rel.id)" -Body ([Text.Encoding]::UTF8.GetBytes($patch)) -ContentType 'application/json; charset=utf-8' | Out-Null
'发行说明已更新'
