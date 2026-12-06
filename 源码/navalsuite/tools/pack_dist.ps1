param(
    [string]$DistDir = '<旧项目根>\dist\NavalSuite_测试包_V0.1-nevsis(1)',
    [string]$ZipPath = '',
    [string]$GameDir = '<旧项目根>',
    [switch]$SyncPayload
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$src  = Join-Path $root 'dist_src'
if ($ZipPath -eq '') { $ZipPath = (Join-Path (Split-Path -Parent $DistDir) ((Split-Path -Leaf $DistDir) + '.zip')) }

function Say([string]$m) { Write-Host $m }

Say 'NavalSuite 测试包：重新打包'
Say '================================='
Say ('项目目录: ' + $root)
Say ('打包目录: ' + $DistDir)
Say ('输出 zip : ' + $ZipPath)

if (-not (Test-Path $DistDir)) { throw ('打包目录不存在: ' + $DistDir) }
if (-not (Test-Path $src)) { throw ('dist_src 不存在: ' + $src) }

# 1) 脚本源码同步（install/uninstall bat + tools\*.ps1）
Say ''
Say '[1/4] 同步脚本源码'
Get-ChildItem $src -File | ForEach-Object {
    Copy-Item $_.FullName (Join-Path $DistDir $_.Name) -Force
    Say ('  ' + $_.Name)
}
$srcTools = Join-Path $src 'tools'
if (Test-Path $srcTools) {
    $dstTools = Join-Path $DistDir 'tools'
    if (-not (Test-Path $dstTools)) { New-Item -ItemType Directory -Force -Path $dstTools | Out-Null }
    Get-ChildItem $srcTools -File | ForEach-Object {
        Copy-Item $_.FullName (Join-Path $dstTools $_.Name) -Force
        Say ('  tools\' + $_.Name)
    }
}

# 2) README 以项目根为准
Say ''
Say '[2/4] 同步 README.md'
Copy-Item (Join-Path $root 'README.md') (Join-Path $DistDir 'README.md') -Force
Say ('  README.md: ' + (Get-Item (Join-Path $DistDir 'README.md')).Length + ' 字节')

# 3) 可选：从构建输出同步载荷
Say ''
if ($SyncPayload) {
    Say '[3/4] 同步载荷（-SyncPayload）'
    $out = Join-Path $root 'out'
    $pluginSrc = Join-Path $out 'NavalSuite.dll'
    if (Test-Path $pluginSrc) {
        Copy-Item $pluginSrc (Join-Path $DistDir 'BepInEx\plugins\NavalSuite.dll') -Force
        Say ('  NavalSuite.dll: ' + (Get-Item $pluginSrc).Length + ' 字节')
    } else {
        Say '  警告：out\NavalSuite.dll 不存在，保留包内旧 DLL'
    }
    $acsSrc = Join-Path $GameDir 'NavalArt_Data\Managed\Assembly-CSharp.dll'
    if (Test-Path $acsSrc) {
        Copy-Item $acsSrc (Join-Path $DistDir 'gamepatch\Assembly-CSharp.dll') -Force
        Say ('  Assembly-CSharp.dll: ' + (Get-Item $acsSrc).Length + ' 字节')
    } else {
        Say '  警告：游戏目录的 Assembly-CSharp.dll 不存在，保留包内旧 DLL'
    }
} else {
    Say '[3/4] 载荷保持包内现有文件（要同步构建产物请加 -SyncPayload）'
}

# 4) 校验 + 压缩
Say ''
Say '[4/4] 校验并压缩'
$required = @(
    'install.bat', 'uninstall.bat', '安装.bat', '卸载.bat',
    'gamepatch\Assembly-CSharp.dll',
    'BepInEx\plugins\NavalSuite.dll',
    'tools\install.ps1', 'tools\add-l10n.ps1', 'tools\l10n-lines.txt',
    'config-example\NavalSuite',
    'README.md', '更新日志.md', '测试清单.md', '安装说明.txt'
)
foreach ($r in $required) {
    $p = Join-Path $DistDir $r
    if (-not (Test-Path $p)) { throw ('包目录缺少必要文件/目录: ' + $r) }
}
$ip = Join-Path $DistDir 'tools\install.ps1'
$bom = [IO.File]::ReadAllBytes($ip)[0..2]
if (-not ($bom[0] -eq 0xEF -and $bom[1] -eq 0xBB -and $bom[2] -eq 0xBF)) { throw 'tools\install.ps1 缺少 UTF-8 BOM（PS 5.1 会解析失败）' }

if (Test-Path $ZipPath) {
    Remove-Item $ZipPath -Force
    Say ('  已删除旧 zip')
}
Compress-Archive -Path $DistDir -DestinationPath $ZipPath -CompressionLevel Optimal -Force
$zip = Get-Item $ZipPath
$hash = (Get-FileHash $ZipPath -Algorithm SHA256).Hash
Say ''
Say '打包完成'
Say ('  zip : ' + $zip.FullName)
Say ('  大小: ' + $zip.Length + ' 字节')
Say ('  SHA256: ' + $hash)
