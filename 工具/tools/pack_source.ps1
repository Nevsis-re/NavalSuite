# ============================================================
#  打包「源码包」：NavalSuite 插件 + NaSFoundation 启动器 + suilt_rgb 的完整源码
#  ------------------------------------------------------------
#  - 只收源码、构建/打包脚本与文档；不收 out/obj/bin 等构建产物
#  - 包内所有文本都经过一次「本机路径」脱敏（替换成 <游戏目录> / <项目根>）
#  - 产物：发行\dist\分装\07_源码\NavalSuite_源码_<版本>.zip
#
#  用法：powershell -NoProfile -ExecutionPolicy Bypass -File pack_source.ps1
# ============================================================
param(
    [string]$Root = '',
    [string]$Ver = 'V1.0-nevsis(34)'
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent }

$src = Join-Path $Root '源码'
$dist = Join-Path $Root '发行\dist\分装'
$outDir = Join-Path $dist '07_源码'
$stage = Join-Path $Root '发行\dist\_src_stage'
$zip = Join-Path $outDir ("NavalSuite_源码_$Ver.zip")

$utf8bom = New-Object System.Text.UTF8Encoding($true)
$utf8 = New-Object System.Text.UTF8Encoding($false)

# 本机路径 -> 占位符（只替换这些前缀，避免误伤代码里的相对路径）
$scrub = @(
    @('<项目根>', '<项目根>'),
    @('<开发工作区>', '<开发工作区>'),
    @('<游戏目录>', '<游戏目录>'),
    @('<用户目录>', '<用户目录>'),
    @('<工具目录>', '<工具目录>')
)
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
$textExt = @('.cs', '.ps1', '.md', '.txt', '.json', '.xml', '.bat', '.cmd', '.py', '.rsp', '.ini', '.vdf', '.yml')

function Copy-Tree([string]$from, [string]$to) {
    $fromFull = [IO.Path]::GetFullPath($from)
    Get-ChildItem $fromFull -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object {
        $rel = $_.FullName.Substring($fromFull.Length).TrimStart('\')
        if ($rel -match '(^|\\)(out|obj|bin|\.vs|\.git|_tmp|node_modules)(\\|$)') { return }
        if ($_.Name -match '\.(pdb|dll|exe|zip|7z|bak|orig)$') { return }
        if ($_.Name -match '\.bak_') { return }
        if ($_.Name -match '(?i)^scan\.json$|\.log$') { return }
        if ($rel -match '(?i)(^|\\)\.tmp_[^\\]*($|\\)|(^|\\)审计报告($|\\)') { return }
        $dst = Join-Path $to $rel
        $dir = Split-Path -Parent $dst
        if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        $ext = $_.Extension.ToLower()
        if ($textExt -contains $ext) {
            $bytes = [IO.File]::ReadAllBytes($_.FullName)
            $hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
            $t = [Text.Encoding]::UTF8.GetString($bytes)
            if ($hasBom) { $t = $t.TrimStart([char]0xFEFF) }
            foreach ($pair in $pathPatterns) { $t = [regex]::Replace($t, $pair[0], $pair[1]) }
            [IO.File]::WriteAllText($dst, $t, $(if ($hasBom) { $utf8bom } else { $utf8 }))
        } else {
            Copy-Item $_.FullName $dst -Force
        }
    }
}

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$ver = $Ver.Replace('V', '').Replace('-nevsis(', '.').Replace(')', '')   # 1.0.34
$head = @"
NavalSuite / NaSFoundation 源码包 $Ver
========================================

这是插件与启动器的完整源码，构建需要 .NET Framework 的 csc 或 .NET SDK（见 文档\项目结构与构建.md）。
游戏目录不写在脚本里：构建前用 -ManagedDir / -CoreDir 参数，或设置环境变量 NAVALART_DIR=<游戏目录>。

目录：
  源码\navalsuite      NavalSuite 插件（8 个程序集）与配置表编辑器
  源码\nasfoundation   NaSFoundation 启动器（C# WinForms）
  源码\suilt_rgb       独立灯效插件 suilt.RgbLight
  工具\tools           构建/打包/导出脚本
  文档                 项目结构、源码注释审计、完整开发记录
  发行\release         随包的 README / 严正声明 / 功能介绍

许可与声明见 发行\release\严正声明.md。
"@
[IO.File]::WriteAllText((Join-Path $stage '源码包说明.txt'), $head, $utf8bom)

Copy-Tree (Join-Path $src 'navalsuite') (Join-Path $stage '源码\navalsuite')
Copy-Tree (Join-Path $src 'nasfoundation') (Join-Path $stage '源码\nasfoundation')
Copy-Tree (Join-Path $src 'suilt_rgb') (Join-Path $stage '源码\suilt_rgb')
Copy-Tree (Join-Path $Root '工具\tools') (Join-Path $stage '工具\tools')
Copy-Tree (Join-Path $Root '工具\注释工具') (Join-Path $stage '工具\注释工具')
Copy-Tree (Join-Path $Root '文档') (Join-Path $stage '文档')
Copy-Tree (Join-Path $Root '发行\release') (Join-Path $stage '发行\release')
if (Test-Path (Join-Path $Root 'README.md')) { Copy-Item (Join-Path $Root 'README.md') (Join-Path $stage 'README.md') -Force }

# 版本标记写进说明
$verFile = Join-Path $stage 'VERSION.txt'
[IO.File]::WriteAllText($verFile, ("NavalSuite / NaSFoundation 源码包`r`n版本: $Ver`r`n程序集版本: $ver`r`n"), $utf8bom)

if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $stage -Recurse -Force

$fi = Get-Item $zip
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
"OK -> $zip ($($fi.Length) bytes)"
"SHA256 $hash"
