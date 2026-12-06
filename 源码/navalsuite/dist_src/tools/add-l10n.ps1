param([string]$GameDir)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = Read-Host 'NavalArt path' }

$csv = Join-Path $GameDir 'NavalArt_Data\Localization\parts.csv'
$linesFile = Join-Path $PSScriptRoot 'l10n-lines.txt'

if (-not (Test-Path $csv)) {
    Write-Host "  parts.csv not found, skipped: $csv"
    exit 0
}
if (-not (Test-Path $linesFile)) {
    Write-Host "  l10n-lines.txt not found, skipped"
    exit 0
}

$utf8 = New-Object System.Text.UTF8Encoding($false)
$bomUtf8 = New-Object System.Text.UTF8Encoding($true)

$raw = [System.IO.File]::ReadAllText($csv, $utf8)
$newline = if ($raw.Contains("`r`n")) { "`r`n" } else { "`n" }
$lines = [System.IO.File]::ReadAllLines($linesFile, $utf8)

$added = 0
$addText = New-Object System.Text.StringBuilder

foreach ($line in $lines) {
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    if ($line.StartsWith('#')) { continue }
    $csvLine = $line.Trim()
    $key = $csvLine.Split(',')[0].Trim()
    if ($key.Length -eq 0) { continue }
    $needleAtStart = $raw.StartsWith($key + ',')
    $needleInMiddle = $raw.Contains($newline + $key + ',')
    if ($needleAtStart -or $needleInMiddle) { continue }
    [void]$addText.Append($csvLine + $newline)
    $added++
}

if ($added -eq 0) {
    Write-Host '  part names already present, nothing added'
    exit 0
}

$backup = $csv + '.orig_navalsuite'
if (-not (Test-Path $backup)) {
    Copy-Item $csv $backup -Force
    Write-Host "  backup: $backup"
}

if (-not $raw.EndsWith("`n")) { $raw += $newline }
$result = $raw + $addText.ToString()
[System.IO.File]::WriteAllText($csv, $result, $bomUtf8)
Write-Host "  added $added part names to parts.csv"
