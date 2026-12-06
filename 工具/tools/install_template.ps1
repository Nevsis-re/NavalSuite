<#
  NavalSuite 测试包 一键安装脚本

  - 所有路径都相对安装包位置，脚本里不写死任何电脑上的路径
  - 游戏根目录由使用者填入：-GameDir "<游戏目录>"；不填则运行时提示输入
  - 检测 BepInEx 5（x64）：缺少时从 GitHub Releases 自动下载并安装
    * 可离线：把 BepInEx_win_x64_*.zip 放到安装包根目录并改名 bepinex.zip
    * 或：powershell -File tools\install.ps1 -GameDir "<游戏目录>" -BepInExZip "<bepinex.zip>"
  - 备份并安装插件（suilt.NavalSuite*.dll 共 8 个程序集 / FarEngagement.dll）
  - **不修改游戏程序集**：所有功能都在运行时用 Harmony 注入原版 Assembly-CSharp
  - 首次安装时复制示例配置，并给 parts.csv 追加新零件的中英文名

  用法：
    安装.bat（双击，按提示输入游戏目录）
    安装.bat "<游戏目录>"
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\install.ps1 -GameDir "<游戏目录>" [-BepInExZip "<zip>"] [-BepInExVersion 5.4.23.6] [-BepInExUrl "<url>"] [-BepInExMirror "<镜像>"]
#>
param(
    [string]$GameDir = '',
    [string]$BepInExZip = '',
    [string]$BepInExUrl = '',
    [string]$BepInExVersion = '',
    [string]$BepInExMirror = ''
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$script:pack = Split-Path -Parent $PSScriptRoot
$script:UserAgent = 'navalsuite-installer'
$script:ZipOverride = $BepInExZip
$script:UrlOverride = $BepInExUrl
$script:VersionOverride = $BepInExVersion
$script:MirrorOverride = $BepInExMirror

$script:MirrorPrefixes = @(
    '',
    'https://ghfast.top/',
    'https://ghproxy.net/',
    'https://gh-proxy.com/'
)

function Say([string]$m) { Write-Host $m }
function SayStep([string]$m) { Write-Host ''; Write-Host $m }
function Die([string]$m) {
    Write-Host ''
    Write-Host ("错误：" + $m) -ForegroundColor Red
    exit 1
}

function Normalize-Path([string]$p) {
    if ([string]::IsNullOrWhiteSpace($p)) { return '' }
    $p = $p.Trim()
    $p = $p.Trim('"')
    $p = $p.Trim()
    $p = $p.TrimEnd('\')
    return $p
}

function Test-GameDir([string]$p) {
    $p = Normalize-Path $p
    if ($p -eq '') { return $false }
    if (-not [IO.Directory]::Exists($p)) { return $false }
    return [IO.File]::Exists((Join-Path $p 'NavalArt.exe'))
}

function Ask-GameDir {
    Say '请把游戏根目录（包含 NavalArt.exe 的那一层）粘贴进来。'
    Say '例如：<盘符>:\SteamLibrary\steamapps\common\NavalArt'
    for ($i = 0; $i -lt 5; $i++) {
        Say ''
        $p = Normalize-Path (Read-Host '游戏目录（直接回车退出）')
        if ($p -eq '') { return '' }
        if (Test-GameDir $p) { return $p }
        Say ('  这个目录里没有 NavalArt.exe：' + $p)
    }
    return ''
}


function Get-CandidateUrls([string[]]$urls, [string]$mirror) {
    $list = New-Object System.Collections.Generic.List[string]
    $prefixes = @()
    if ($mirror -ne '') { $prefixes += $mirror }
    $prefixes += $script:MirrorPrefixes
    foreach ($u in $urls) {
        if ([string]::IsNullOrWhiteSpace($u)) { continue }
        foreach ($p in $prefixes) {
            if ($p -eq '') {
                if (-not $list.Contains($u)) { $list.Add($u) }
                continue
            }
            if ($u.StartsWith('https://github.com/')) {
                $cand = $p + $u
                if (-not $list.Contains($cand)) { $list.Add($cand) }
            }
        }
    }
    return $list
}

function Invoke-Native([string]$exe, [string[]]$arguments) {
    # Windows PowerShell 5.1 在 $ErrorActionPreference='Stop' 时会把原生命令写往 stderr 的内容
    # 包装成 NativeCommandError 并中断脚本；这里临时放宽策略、吞掉输出，只回传退出码与文本。
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = & $exe @arguments 2>&1
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $prev
    }
    $result = New-Object psobject
    $result | Add-Member -MemberType NoteProperty -Name Code -Value $code
    $result | Add-Member -MemberType NoteProperty -Name Output -Value $out
    return $result
}

function Save-File([string]$url, [string]$dest) {
    Say ("  下载: " + $url)
    $curl = Get-Command curl.exe -ErrorAction SilentlyContinue
    if ($null -ne $curl) {
        $argsList = @('-L', '--fail', '--silent', '--show-error', '--retry', '1', '--connect-timeout', '15', '--max-time', '300', '-A', $script:UserAgent, '-o', $dest, $url)
        $r = Invoke-Native 'curl.exe' $argsList
        if ($r.Code -eq 0 -and [IO.File]::Exists($dest)) {
            $fi = Get-Item $dest
            if ($fi.Length -gt 200000) {
                Say ("  完成: " + $fi.Length + " 字节")
                return $true
            }
        }
        Remove-Item $dest -Force -ErrorAction SilentlyContinue
        return $false
    }
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing -TimeoutSec 900 -Headers @{ 'User-Agent' = $script:UserAgent }
        if ([IO.File]::Exists($dest) -and (Get-Item $dest).Length -gt 200000) {
            Say ("  完成: " + (Get-Item $dest).Length + " 字节")
            return $true
        }
    } catch { }
    Remove-Item $dest -Force -ErrorAction SilentlyContinue
    return $false
}

function Save-FileManaged([string]$url, [string]$dest) {
    # curl.exe 不可用/被拦截时，改用 Invoke-WebRequest（PS 5.1 与 7 都可用，走 WinHTTP/系统代理）
    Say ("  下载(备用): " + $url)
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $oldProgress = $ProgressPreference
        $ProgressPreference = 'SilentlyContinue'
        try {
            Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing -TimeoutSec 900 -UserAgent $script:UserAgent -ErrorAction Stop
        } finally {
            $ProgressPreference = $oldProgress
        }
        if ([IO.File]::Exists($dest)) {
            $len = (Get-Item $dest).Length
            if ($len -gt 200000) {
                Say ("  完成: " + $len + " 字节")
                return $true
            }
        }
    } catch {
        Say ("  失败: " + $_.Exception.Message)
    }
    Remove-Item $dest -Force -ErrorAction SilentlyContinue
    return $false
}

function Test-BepInExZip([string]$path) {
    if ([string]::IsNullOrWhiteSpace($path)) { return $false }
    if (-not [IO.File]::Exists($path)) { return $false }
    $tar = Get-Command tar.exe -ErrorAction SilentlyContinue
    if ($null -ne $tar) {
        $r = Invoke-Native 'tar.exe' @('-tf', $path)
        if ($r.Code -eq 0 -and $r.Output) {
            $hit = @($r.Output | Where-Object { $_ -match 'BepInEx/core/BepInEx\.dll$' })
            return ($hit.Count -gt 0)
        }
    }
    try {
        Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction Stop
        $zip = [IO.Compression.ZipFile]::OpenRead($path)
        try {
            $hit = @($zip.Entries | Where-Object { $_.FullName -match 'BepInEx/core/BepInEx\.dll$' })
            return ($hit.Count -gt 0)
        } finally {
            $zip.Dispose()
        }
    } catch {
        return $false
    }
}

function Expand-BepInExZip([string]$zipPath, [string]$dst) {
    if ([IO.Directory]::Exists($dst)) { Remove-Item $dst -Recurse -Force -ErrorAction SilentlyContinue }
    New-Item -ItemType Directory -Force -Path $dst | Out-Null
    $tar = Get-Command tar.exe -ErrorAction SilentlyContinue
    if ($null -ne $tar) {
        $r = Invoke-Native 'tar.exe' @('-xf', $zipPath, '-C', $dst)
        if ([IO.File]::Exists((Join-Path $dst 'BepInEx\core\BepInEx.dll'))) { return $true }
    }
    try {
        Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction Stop
        [IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $dst)
    } catch {
        return $false
    }
    return [IO.File]::Exists((Join-Path $dst 'BepInEx\core\BepInEx.dll'))
}

function Get-BepInExInfo([string]$version) {
    $info = New-Object psobject
    $info | Add-Member -MemberType NoteProperty -Name Tag -Value ''
    $info | Add-Member -MemberType NoteProperty -Name Asset -Value ''
    $info | Add-Member -MemberType NoteProperty -Name Urls -Value @()

    if ($version -ne '') {
        $tag = $version
        if (-not $tag.StartsWith('v')) { $tag = 'v' + $tag }
        $ver = $tag.TrimStart('v')
        $asset = 'BepInEx_win_x64_' + $ver + '.zip'
        $info.Tag = $tag
        $info.Asset = $asset
        $info.Urls = @('https://github.com/BepInEx/BepInEx/releases/download/' + $tag + '/' + $asset)
        return $info
    }

    $rels = $null
    try {
        $rels = Invoke-RestMethod -Uri 'https://api.github.com/repos/BepInEx/BepInEx/releases?per_page=100' -Headers @{ 'User-Agent' = $script:UserAgent } -TimeoutSec 30
    } catch {
        Say ("  提示：GitHub Release 列表读取失败（" + $_.Exception.Message + "），改用内置版本号。")
    }

    $pick = $null
    if ($rels) {
        $pick = $rels |
            Where-Object { (-not $_.draft) -and (-not $_.prerelease) -and ($_.tag_name -match '^v?5\.') } |
            Sort-Object -Property @{ Expression = { try { [version]($_.tag_name.TrimStart('v')) } catch { [version]'0.0.0' } } } -Descending |
            Select-Object -First 1
    }
    if ($pick) {
        $asset = @($pick.assets | Where-Object { $_.name -match '^BepInEx_win_x64_.*\.zip$' })
        if ($asset.Count -gt 0) {
            $info.Tag = $pick.tag_name
            $info.Asset = $asset[0].name
            $info.Urls = @($asset[0].browser_download_url)
            return $info
        }
    }

    # GitHub 不可用时的内置回退版本（5.4.x x64）
    $info.Tag = 'v5.4.23.6'
    $info.Asset = 'BepInEx_win_x64_5.4.23.6.zip'
    $info.Urls = @('https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x64_5.4.23.6.zip')
    return $info
}

function Install-BepInEx([string]$game) {
    $tmp = Join-Path $env:TEMP ('navalsuite-bepinex-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    try {
        $zipPath = ''
        $tagLabel = '本地包'

        # 1) 本地 zip 优先
        $locals = New-Object System.Collections.Generic.List[string]
        if ($script:ZipOverride -ne '') { $locals.Add($script:ZipOverride) }
        if (-not [string]::IsNullOrWhiteSpace($env:NAVALSUITE_BEPINEX_ZIP)) { $locals.Add($env:NAVALSUITE_BEPINEX_ZIP) }
        $locals.Add((Join-Path $script:pack 'bepinex.zip'))
        $locals.Add((Join-Path $script:pack 'BepInEx.zip'))
        foreach ($l in $locals) {
            if ([string]::IsNullOrWhiteSpace($l)) { continue }
            if (-not [IO.File]::Exists($l)) { continue }
            if (Test-BepInExZip $l) {
                $zipPath = $l
                Say ("  使用本地安装包: " + $l)
                break
            }
            Say ("  警告：不是有效的 BepInEx 包，已忽略: " + $l)
        }

        # 2) 下载
        if ($zipPath -eq '') {
            $info = $null
            $urls = @()
            if ($script:UrlOverride -ne '') {
                $urls = @($script:UrlOverride)
                $tagLabel = '指定链接'
            } else {
                $info = Get-BepInExInfo $script:VersionOverride
                $tagLabel = $info.Tag
                Say ("  目标版本: " + $info.Tag + " (" + $info.Asset + ")")
                $urls = Get-CandidateUrls -urls $info.Urls -mirror $script:MirrorOverride
            }
            $dl = Join-Path $tmp 'bepinex.zip'
            $got = $false
            $rounds = 3
            for ($round = 1; $round -le $rounds -and -not $got; $round++) {
                if ($round -gt 1) {
                    Say ("  第 " + $round + " 轮重试（上一次被限流/超时）...")
                    Start-Sleep -Seconds (2 * ($round - 1))
                }
                foreach ($u in $urls) {
                    if (Save-File -url $u -dest $dl) {
                        if (Test-BepInExZip $dl) {
                            $zipPath = $dl
                            $got = $true
                            break
                        }
                        Say '  警告：下载到的文件不是有效的 BepInEx 包，换下一个地址重试。'
                    }
                }
            }
            if (-not $got) {
                # curl 全程失败时，再用 .NET HttpClient 试一遍（有些网络只拦 curl）
                foreach ($u in $urls) {
                    if (Save-FileManaged -url $u -dest $dl) {
                        if (Test-BepInExZip $dl) {
                            $zipPath = $dl
                            $got = $true
                            break
                        }
                    }
                }
            }
        }

        # 3) 手动兜底
        if ($zipPath -eq '') {
            Say ''
            Say '自动下载失败了（网络原因）。可以手动安装：'
            Say '  1. 浏览器打开 https://github.com/BepInEx/BepInEx/releases'
            Say '  2. 下载最新 5.4.x 的 BepInEx_win_x64_*.zip'
            Say '  3. 把它放到本安装包根目录，改名 bepinex.zip'
            Say '  4. 重新运行 安装.bat'
            if ([Environment]::UserInteractive) {
                Say ''
                $manual = Normalize-Path (Read-Host '或现在粘贴 BepInEx zip 的完整路径（直接回车跳过）')
                if ($manual -ne '' -and (Test-BepInExZip $manual)) {
                    $zipPath = $manual
                    $tagLabel = '手动指定'
                }
            }
            if ($zipPath -eq '') { throw 'BepInEx 下载/定位失败，安装中止。' }
        }

        # 4) 解包
        $stage = Join-Path $tmp 'stage'
        if (-not (Expand-BepInExZip -zipPath $zipPath -dst $stage)) { throw '解包 BepInEx 失败（zip 可能损坏）。' }

        # 5) 备份可能被覆盖的 loader 文件
        $loaderFiles = @('winhttp.dll', 'doorstop_config.ini', '.doorstop_version', 'changelog.txt')
        foreach ($name in $loaderFiles) {
            $dst = Join-Path $game $name
            if ([IO.File]::Exists($dst)) {
                $bak = $dst + '.pre_navalsuite_bepinex'
                if (-not [IO.File]::Exists($bak)) {
                    [IO.File]::Copy($dst, $bak, $true)
                    Say ("  备份: " + $bak)
                }
            }
        }

        # 6) 复制到游戏目录
        Say ("  安装 BepInEx 到: " + $game)
        $items = @([IO.Directory]::GetDirectories($stage)) + @([IO.Directory]::GetFiles($stage))
        foreach ($item in $items) {
            $name = [IO.Path]::GetFileName($item)
            $dst = Join-Path $game $name
            if ([IO.Directory]::Exists($item)) {
                if ([IO.Directory]::Exists($dst)) {
                    Copy-Item -Path (Join-Path $item '*') -Destination $dst -Recurse -Force
                } else {
                    Copy-Item -Path $item -Destination $game -Recurse -Force
                }
            } else {
                Copy-Item -Path $item -Destination $dst -Force
            }
        }

        $plugins = Join-Path $game 'BepInEx\plugins'
        if (-not [IO.Directory]::Exists($plugins)) { New-Item -ItemType Directory -Force -Path $plugins | Out-Null }

        $core = Join-Path $game 'BepInEx\core\BepInEx.dll'
        if (-not [IO.File]::Exists($core)) { throw 'BepInEx 安装后没有找到 BepInEx\core\BepInEx.dll。' }

        $marker = Join-Path $game 'BepInEx\_installed_by_navalsuite.txt'
        $lines = @(
            'NavalSuite 安装脚本：BepInEx 由本脚本自动安装',
            ('版本: ' + $tagLabel),
            ('安装包: ' + [IO.Path]::GetFileName($zipPath)),
            ('时间: ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')),
            '说明：卸载测试包（卸载.bat）不会删除 BepInEx。要移除 BepInEx，请删除 BepInEx 目录与 winhttp.dll / doorstop_config.ini / .doorstop_version。'
        )
        [IO.File]::WriteAllLines($marker, $lines, (New-Object System.Text.UTF8Encoding($true)))
        Say ("  已写入标记文件: " + $marker)
    } finally {
        Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# ================================ 主流程 ================================

Say 'NavalSuite 测试包 安装程序'
Say '=========================================='

$game = Normalize-Path $GameDir
if (-not (Test-GameDir $game)) {
    if ($game -ne '') { Say ('指定的游戏目录无效，请重新输入：' + $game) }
    $game = Ask-GameDir
    if ($game -eq '') { Die '未提供有效的游戏目录，安装中止。' }
}
Say ("游戏目录: " + $game)

if (-not [IO.Directory]::Exists((Join-Path $game 'NavalArt_Data\Managed'))) {
    Die ('游戏目录结构不完整（缺少 NavalArt_Data\Managed）：' + $game)
}

$proc = Get-Process -Name NavalArt -ErrorAction SilentlyContinue
if ($null -ne $proc) { Die '检测到 NavalArt.exe 正在运行，请先完全退出游戏再安装。' }

$bepCore = Join-Path $game 'BepInEx\core\BepInEx.dll'
$bepCore6 = Join-Path $game 'BepInEx\core\BepInEx.Core.dll'
Say ''
if ([IO.File]::Exists($bepCore)) {
    $ver = ''
    try { $ver = ([Diagnostics.FileVersionInfo]::GetVersionInfo($bepCore)).FileVersion } catch { $ver = '' }
    if ($ver -eq '') { $ver = '未知版本' }
    Say ("BepInEx: 已安装 " + $ver)
} elseif ([IO.File]::Exists($bepCore6)) {
    Die '检测到 BepInEx 6（BepInEx\core\BepInEx.Core.dll）。本测试包需要 BepInEx 5.4.x（x64），请先移除 BepInEx 6 再安装。'
} else {
    Say 'BepInEx: 未检测到，开始自动安装 BepInEx 5（x64）...'
    $installed = $false
    try {
        Install-BepInEx -game $game
        $installed = $true
    } catch {
        Say ''
        Say ('BepInEx 自动安装失败：' + $_.Exception.Message)
        Say ''
        Say '处理办法（任选一种）：'
        Say '  A. 确认能访问 GitHub 后重新运行 安装.bat'
        Say '  B. 手动下载 https://github.com/BepInEx/BepInEx/releases 里最新的 5.4.x BepInEx_win_x64_*.zip，'
        Say '     放到本安装包根目录并改名 bepinex.zip，再重新运行'
        Say '  C. 已经装过 BepInEx 5 的话，把游戏目录指对再试'
    }
    if (-not $installed) { Die 'BepInEx 未就绪，安装中止。' }
    $ver = ''
    try { $ver = ([Diagnostics.FileVersionInfo]::GetVersionInfo($bepCore)).FileVersion } catch { $ver = '' }
    Say ("BepInEx: 已安装 " + $ver)
}

$managed = Join-Path $game 'NavalArt_Data\Managed'
$plugins = Join-Path $game 'BepInEx\plugins'
$cfgRoot = Join-Path $game 'BepInEx\config'
$src = $script:pack

if (-not [IO.Directory]::Exists($plugins)) { New-Item -ItemType Directory -Force -Path $plugins | Out-Null }

SayStep '[1/5] 检查安装包文件'
$pluginsSrcDir = Join-Path $src 'BepInEx\plugins'
$suiteSrcs = @(Get-ChildItem $pluginsSrcDir -Filter 'suilt.*.dll' -File -ErrorAction SilentlyContinue)
if ($suiteSrcs.Count -eq 0) { Die ('安装包不完整，缺少插件：' + $pluginsSrcDir + '\suilt.*.dll') }
$farSrc = Join-Path $src 'BepInEx\plugins\FarEngagement.dll'
Say ('  安装包文件完整（插件 ' + $suiteSrcs.Count + ' 个 dll）')

SayStep '[2/5] 备份原文件（仅首次安装）'
# 本安装包默认不替换游戏程序集；但启动器「程序集接口」页可以往 Assembly-CSharp 注入门面类型，
# 那种情况下这里只做识别、不动它（否则会把用户自己打的接口补丁冲掉）。
$acsPath = Join-Path $managed 'Assembly-CSharp.dll'
$acsBak = Join-Path $managed 'Assembly-CSharp.dll.orig_navalsuite'
$cspRec = Join-Path $game 'BepInEx\config\NaSFoundation\csp_patch.txt'
$acsPatched = $false
if ([IO.File]::Exists($acsPath) -and [IO.File]::Exists($cspRec)) {
    try {
        $recText = [IO.File]::ReadAllText($cspRec)
        $m = [regex]::Match($recText, '补丁后 SHA256:\s*([0-9A-Fa-f]{64})')
        if ($m.Success) {
            $curHash = (Get-FileHash -Path $acsPath -Algorithm SHA256).Hash
            if ($curHash -ieq $m.Groups[1].Value) {
                $acsPatched = $true
                Say '  检测到启动器注入过接口门面（NaSApi.Api），保留现状：安装不会覆盖游戏程序集'
            }
        }
    } catch { }
}
if (-not $acsPatched) {
    if ([IO.File]::Exists($acsBak)) {
        $curLen = (Get-Item $acsPath).Length
        if ($curLen -eq 4999680) {
            Copy-Item -Path $acsBak -Destination $acsPath -Force
            Say '  检测到以前安装的「原生改造版」游戏补丁，已还原成原版 Assembly-CSharp.dll'
        } else {
            Say '  游戏程序集本来就是原版，无需还原'
        }
    } else {
        Say '  游戏程序集保持原样（安装包不修改 Assembly-CSharp.dll）'
    }
}
foreach ($f in $suiteSrcs) {
    $cur = Join-Path $plugins $f.Name
    if ([IO.File]::Exists($cur)) {
        $bak = $cur + '.orig_navalsuite'
        if (-not [IO.File]::Exists($bak)) {
            Copy-Item -Path $cur -Destination $bak -Force
            Say ("  备份: " + $bak)
        }
    }
}

SayStep '[3/5] 安装插件'
foreach ($f in $suiteSrcs) {
    Copy-Item -Path $f.FullName -Destination (Join-Path $plugins $f.Name) -Force
}
Say ('  插件已安装：' + $suiteSrcs.Count + ' 个 dll（suilt.*.dll：NavalSuite 8 个 + 独立灯效插件 suilt.RgbLight.dll，全部走运行时补丁）')
if ([IO.File]::Exists($farSrc)) {
    Copy-Item -Path $farSrc -Destination (Join-Path $plugins 'FarEngagement.dll') -Force
    Say '  FarEngagement.dll 已安装'
}

SayStep '[4/5] 配置表编辑器（可选）'
$editorSrc = Join-Path $src 'editor\editor.ps1'
if ([IO.File]::Exists($editorSrc)) {
    Copy-Item -Path $editorSrc -Destination (Join-Path $game 'editor.ps1') -Force
    $cmdSrc = Join-Path $src 'editor\配置表编辑器.cmd'
    if ([IO.File]::Exists($cmdSrc)) {
        Copy-Item -Path $cmdSrc -Destination (Join-Path $game '配置表编辑器.cmd') -Force
    }
    $splitSrc = Join-Path $src 'editor\tools\split_part_data.ps1'
    if ([IO.File]::Exists($splitSrc)) {
        $gtools = Join-Path $game 'tools'
        if (-not [IO.Directory]::Exists($gtools)) { New-Item -ItemType Directory -Force -Path $gtools | Out-Null }
        Copy-Item -Path $splitSrc -Destination (Join-Path $gtools 'split_part_data.ps1') -Force
    }
    $exportSrc = Join-Path $src 'editor\tools\export_mod_parts.ps1'
    if ([IO.File]::Exists($exportSrc)) {
        $gtools = Join-Path $game 'tools'
        if (-not [IO.Directory]::Exists($gtools)) { New-Item -ItemType Directory -Force -Path $gtools | Out-Null }
        Copy-Item -Path $exportSrc -Destination (Join-Path $gtools 'export_mod_parts.ps1') -Force
    }
    Say ('  编辑器: ' + (Join-Path $game 'editor.ps1'))
    Say ('  双击游戏目录里的「配置表编辑器.cmd」即可打开（自动读取 BepInEx\config\NavalSuite）')
} else {
    Say '  跳过编辑器（安装包里没有 editor\editor.ps1）'
}
SayStep '[5/5] 示例配置与本地化'
$cfgDir = Join-Path $cfgRoot 'NavalSuite'
if (-not [IO.Directory]::Exists($cfgDir)) {
    New-Item -ItemType Directory -Force -Path $cfgDir | Out-Null
    Copy-Item -Path (Join-Path $src 'config-example\NavalSuite\*.txt') -Destination $cfgDir -Force
    Say ('  示例配置已复制: ' + $cfgDir)
} else {
    Say '  配置目录已存在，保留测试者自己的配置'
}
$l10n = Join-Path $src 'tools\add-l10n.ps1'
if ([IO.File]::Exists($l10n)) {
    try {
        & $l10n $game
    } catch {
        Say ('  警告：本地化追加失败（不影响插件使用）：' + $_.Exception.Message)
    }
} else {
    Say '  跳过本地化：tools\add-l10n.ps1 不存在'
}

Say ''
Say '安装完成。'
Say ('  插件:     ' + $plugins + '\suilt.*.dll（' + $suiteSrcs.Count + ' 个）')
Say ('  配置目录: ' + $cfgDir)
Say '  游戏程序集未改动（全部功能由插件在运行时注入）。'
Say ''
Say '启动游戏，主菜单版本号后面应出现 V1.0-nevsis(34)。'
Say '如需反馈问题，请附上这两个日志：'
Say ('  ' + (Join-Path $game 'BepInEx\LogOutput.log'))
Say ('  ' + (Join-Path $env:USERPROFILE 'AppData\LocalLow\RZEntertainment\NavalArt\Player.log'))
exit 0
