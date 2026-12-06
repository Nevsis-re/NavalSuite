param([string]$Root = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($true)
$any = $false
Get-ChildItem $Root -Filter *.ps1 -Recurse | ForEach-Object {
    $bytes = [IO.File]::ReadAllBytes($_.FullName)
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { return }
    $text = [Text.Encoding]::UTF8.GetString($bytes)
    [IO.File]::WriteAllText($_.FullName, $text, $utf8)
    'BOM added: ' + $_.Name
    $any = $true
}
if (-not $any) { 'all ps1 already have BOM, or none found' }
