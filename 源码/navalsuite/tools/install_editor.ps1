# Copy the config-table editor into the game root so it can be double-clicked.
# ASCII-only body (PS 5.1 + GBK console).
param(
    [string] $Src = '<开发工作区>\navalsuite',
    [string] $Dst = '<旧项目根>'
)

Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force

$utf8 = New-Object System.Text.UTF8Encoding($true)

$editor = Join-Path $Src 'editor.ps1'
if (-not [IO.File]::Exists($editor)) { Write-Host "missing: $editor"; exit 1 }
[IO.File]::WriteAllText((Join-Path $Dst 'editor.ps1'), [IO.File]::ReadAllText($editor), $utf8)

$cmd = @([IO.Directory]::GetFiles($Src, '*.cmd', 'TopDirectoryOnly'))
if ($cmd.Count -eq 0) { Write-Host 'warning: no .cmd found in source'; }
foreach ($c in $cmd) {
    $name = [IO.Path]::GetFileName($c)
    [IO.File]::WriteAllText((Join-Path $Dst $name), [IO.File]::ReadAllText($c), $utf8)
    Write-Host ("copied: " + $name)
}

Write-Host ("editor -> " + (Join-Path $Dst 'editor.ps1'))
Get-ChildItem $Dst -Filter 'editor.ps1' | ForEach-Object { Write-Host ("  " + $_.Name + " " + $_.Length + " bytes") }
Get-ChildItem $Dst -Filter '*.cmd' | ForEach-Object { Write-Host ("  " + $_.Name + " " + $_.Length + " bytes") }
