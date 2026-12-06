param(
    [string]$GameDir = "",
    [switch]$NoBuild,
    [switch]$KeepLegacy,
    [switch]$Rollback,
    [switch]$NoTables,
    [switch]$NoWiki,
    [switch]$NoEditor,
    [switch]$NoTools
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
# 游戏根目录：-GameDir 或环境变量 NAVALART_DIR，由使用者提供
$game = if ($GameDir) { $GameDir } elseif ($env:NAVALART_DIR) { $env:NAVALART_DIR } else { '' }
if (-not $game) { throw '请指定游戏目录：deploy.ps1 -GameDir "<游戏目录>"，或设置环境变量 NAVALART_DIR' }
$plugins = Join-Path $game 'BepInEx\plugins'
$cfgRoot = Join-Path $game 'BepInEx\config'
$suiteCfg = Join-Path $cfgRoot 'NavalSuite'
$disabled = Join-Path $game 'BepInEx\_navalsuite_disabled'

function MoveFile([string]$src, [string]$dst) {
    $dir = [IO.Path]::GetDirectoryName($dst)
    if ($dir -and -not [IO.Directory]::Exists($dir)) { [IO.Directory]::CreateDirectory($dir) | Out-Null }
    if ([IO.File]::Exists($dst)) { [IO.File]::Delete($dst) }
    [IO.File]::Move($src, $dst)
}

# ---------------- 0. 回滚 ----------------
# 把 4 个旧插件放回 plugins、把 NavalSuite.dll 挪走。配置表保留（下次部署还会用到）。
if ($Rollback) {
    if (-not [IO.Directory]::Exists($disabled)) { throw "找不到停用目录: $disabled" }
    $restored = 0
    foreach ($name in 'NavalMissileTweaks', 'NavalWeaponOverrides', 'NavalWingmanCommander', 'NavalArtPlus') {
        $src = Join-Path $disabled "$name.dll"
        if ([IO.File]::Exists($src)) {
            MoveFile $src (Join-Path $plugins "$name.dll")
            "恢复旧插件: $name.dll"
            $restored++
        }
    }
    $suite = Join-Path $plugins 'NavalSuite.dll'
    if ([IO.File]::Exists($suite)) {
        MoveFile $suite (Join-Path $disabled 'NavalSuite.dll')
        "停用 NavalSuite.dll"
    }
    "回滚完成：恢复 $restored 个旧插件。配置表保留在 $suiteCfg"
    exit 0
}

if (-not $NoBuild) {
    & (Join-Path $root 'build.ps1')
    if ($LASTEXITCODE -ne 0) { throw '编译失败，已中止部署' }
}

# ---------------- 0.5 补齐缺失的配置表模板 ----------------
# 已存在的表不会被覆盖（只写新建）。加 -NoTables 可跳过。
if (-not $NoTables) {
    & (Join-Path $root 'tablegen.ps1') | Out-Null
    if ($LASTEXITCODE -ne 0) { '警告: 配置表生成失败（不影响部署）' }
}

if (-not [IO.Directory]::Exists($suiteCfg)) { [IO.Directory]::CreateDirectory($suiteCfg) | Out-Null }

# ---------------- 0.6 由 wiki CSV 重新统计众数默认值 ----------------
# data\wiki_*.csv 存在时才会重算，产出 config\NavalSuite\_wiki_defaults.txt。
# 加 -NoWiki 可跳过。
if (-not $NoWiki) {
    $wikiData = Join-Path $root 'data'
    $hasCsv = $false
    if ([IO.Directory]::Exists($wikiData)) {
        $hasCsv = @([IO.Directory]::GetFiles($wikiData, 'wiki_*.csv')).Count -gt 0
    }
    if ($hasCsv) {
        & (Join-Path $root 'tools\mode_fill.ps1') -Quiet | Out-Null
        if ($LASTEXITCODE -ne 0) { '警告: 众数统计失败（不影响部署）' }
    }

    # ---------------- 0.7 按零件型号重新生成索引与型号数值 ----------------
    # 产出 _part_index.txt（人看）与 _part_values.txt（插件按型号取值用）。
    # 数据源：游戏本地化的 parts.csv + plugins\partdump.csv，缺了只跳过。
    $partsCsv = Join-Path $game 'NavalArt_Data\Localization\parts.csv'
    $dumpCsv = Join-Path $cfgRoot '..\plugins\partdump.csv'
    if ([IO.File]::Exists($partsCsv) -and [IO.File]::Exists($dumpCsv) -and $hasCsv) {
        & (Join-Path $root 'tools\part_index.ps1') -DataDir $wikiData -Quiet | Out-Null
        if ($LASTEXITCODE -ne 0) { '警告: 零件索引生成失败（不影响部署）' }
    }
}

# ---------------- 1. 迁移旧的武器覆盖表 ----------------
$oldWeapons = Join-Path $cfgRoot 'NavalWeaponOverrides.txt'
$newWeapons = Join-Path $suiteCfg 'weapons.txt'
if ([IO.File]::Exists($oldWeapons) -and -not [IO.File]::Exists($newWeapons)) {
    $lines = [IO.File]::ReadAllLines($oldWeapons)
    $keep = New-Object System.Collections.Generic.List[string]
    foreach ($l in $lines) {
        $t = $l.Trim()
        if ($t.Length -eq 0) { continue }
        if ($t.StartsWith('#')) { continue }
        $keep.Add($t)
    }
    [IO.File]::WriteAllLines($newWeapons, $keep, (New-Object System.Text.UTF8Encoding($false)))
    "迁移武器覆盖: $($keep.Count) 条 -> $newWeapons"
} elseif ([IO.File]::Exists($newWeapons)) {
    "武器覆盖表已存在，跳过迁移: $newWeapons"
}

# ---------------- 2. 迁移旧的导弹 cfg ----------------
$oldMissileCfg = Join-Path $cfgRoot 'yourname.navalmissiletweaks.cfg'
$newMissiles = Join-Path $suiteCfg 'missiles.txt'
if ([IO.File]::Exists($oldMissileCfg) -and -not [IO.File]::Exists($newMissiles)) {
    $kv = @{}
    foreach ($l in [IO.File]::ReadAllLines($oldMissileCfg)) {
        $m = [regex]::Match($l, '^\s*([A-Za-z_][\w]*)\s*=\s*(.*)$')
        if ($m.Success) { $kv[$m.Groups[1].Value] = $m.Groups[2].Value.Trim() }
    }
    function BoolStr([string]$v, [string]$def) {
        if (-not $v) { return $def }
        if ($v -match '^(true|1)$') { return '1' }
        if ($v -match '^(false|0)$') { return '0' }
        return $def
    }
    $out = New-Object System.Collections.Generic.List[string]
    $out.Add(('global.salvoFire = ' + (BoolStr $kv['EnableSalvoFire'] '1')))
    $out.Add(('global.rateLimit = ' + (BoolStr $kv['EnforceRateLimit'] '1')))
    $out.Add(('global.requireFireControl = ' + (BoolStr $kv['EnforceRateLimit'] '1')))
    if ($kv['FireControlRadarIds']) { $out.Add(('global.fireControlRadarIds = ' + ($kv['FireControlRadarIds'].TrimEnd(',')))) }
    if ($kv['AntiFlyObjectInterval']) { $out.Add(('global.antiFlyObjectInterval = ' + $kv['AntiFlyObjectInterval'])) }
    if ($kv['EnableDynamicInterception']) { $out.Add(('global.dynamicInterception = ' + (BoolStr $kv['EnableDynamicInterception'] '1'))) }
    if ($kv['SpeedPenaltyBase']) { $out.Add(('global.speedPenaltyBase = ' + $kv['SpeedPenaltyBase'])) }
    if ($kv['MinInterceptionRate']) { $out.Add(('global.minInterceptionRate = ' + $kv['MinInterceptionRate'])) }
    [IO.File]::WriteAllLines($newMissiles, $out, (New-Object System.Text.UTF8Encoding($false)))
    "迁移导弹机制: $($out.Count) 条 -> $newMissiles"
}

# ---------------- 3. 部署 DLL ----------------
$dll = Join-Path $root 'out\NavalSuite.dll'
if (-not [IO.File]::Exists($dll)) { throw "找不到产物: $dll" }
$target = Join-Path $plugins 'NavalSuite.dll'
if ([IO.File]::Exists($target)) {
    $bak = $target + '.bak'
    if ([IO.File]::Exists($bak)) { [IO.File]::Delete($bak) }
    [IO.File]::Move($target, $bak)
}
[IO.File]::Copy($dll, $target, $true)
"部署: $target ($((Get-Item $target).Length) bytes)"

# ---------------- 4. 停用被合并的旧插件 ----------------
# 注意：BepInEx 会递归扫描 plugins 目录下所有 dll，所以旧插件的 obj\Debug 副本也会被加载并刷
# “Skipping because a newer version exists”。被合并的插件 dll 和所有 obj 副本统一挪到
# BepInEx\_navalsuite_disabled 下（不在 plugins 里，不会被扫到）。$disabled / MoveFile 在文件顶部定义。
if (-not [IO.Directory]::Exists($disabled)) { [IO.Directory]::CreateDirectory($disabled) | Out-Null }

if (-not $KeepLegacy) {
    # 4 个被合并的插件现在全部有对应模块（Weapons/Missiles、Wingman、AirPlus），
    # 旧 dll 必须停用，否则会和 NavalSuite 里的同名补丁重复生效。
    foreach ($name in 'NavalMissileTweaks', 'NavalWeaponOverrides', 'NavalWingmanCommander', 'NavalArtPlus') {
        $src = Join-Path $plugins "$name.dll"
        if ([IO.File]::Exists($src)) {
            MoveFile $src (Join-Path $disabled "$name.dll")
            "停用旧插件: $src"
        }
    }
}

# 清理所有插件子目录里 obj\ 下的 dll 编译副本（BepInEx 会把它们当成重复插件加载）
$objs = [IO.Directory]::GetFiles($plugins, '*.dll', [IO.SearchOption]::AllDirectories) |
    Where-Object { $_ -match '\\obj\\' }
foreach ($o in $objs) {
    $rel = $o.Substring($plugins.Length).TrimStart('\')
    MoveFile $o (Join-Path $disabled $rel)
    "清理 obj 副本: $rel"
}

# ---------------- 5. 把配置表编辑器放到游戏根目录 ----------------
# 双击 <游戏根目录>\配置表编辑器.cmd 即可打开；加 -NoEditor 可跳过。
if (-not $NoEditor) {
    try {
        & (Join-Path $root 'tools\install_editor.ps1') -Src $root -Dst $game | Out-Null
        "编辑器: $(Join-Path $game '配置表编辑器.cmd')"
    } catch {
        "警告: 编辑器复制失败（不影响部署）: $($_.Exception.Message)"
    }
}

# ---------------- 6. 把百科数据脚本与 CSV 放到游戏目录 ----------------
# 结果：<游戏根目录>\生成百科数据.cmd、<游戏根目录>\tools\mode_fill.ps1、
#       <游戏根目录>\tools\part_index.ps1、<游戏根目录>\data\wiki_*.csv
if (-not $NoTools) {
    try {
        & (Join-Path $root 'tools\install_tools.ps1') -Src $root -Dst $game | Out-Null
        "百科脚本: $(Join-Path $game '生成百科数据.cmd')"
    } catch {
        "警告: 百科脚本复制失败（不影响部署）: $($_.Exception.Message)"
    }
}

"部署完成。配置表目录: $suiteCfg"
