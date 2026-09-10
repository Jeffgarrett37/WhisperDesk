[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$distDir = Join-Path $repoRoot 'artifacts\dist'
$checksumPath = Join-Path $distDir 'SHA256SUMS.txt'

if (-not (Test-Path -LiteralPath $distDir -PathType Container)) {
    throw "Distribution directory '$distDir' does not exist."
}

$files = @(
    Get-ChildItem -LiteralPath $distDir -File |
        Where-Object { -not [string]::Equals($_.Name, 'SHA256SUMS.txt', [StringComparison]::OrdinalIgnoreCase) } |
        Sort-Object -Property Name
)
if ($files.Count -eq 0) {
    throw "Distribution directory '$distDir' contains no files to checksum."
}

$lines = foreach ($file in $files) {
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($file.Name)"
}

[System.IO.File]::WriteAllLines($checksumPath, $lines, [System.Text.UTF8Encoding]::new($false))
Write-Host "Created '$checksumPath' with $($files.Count) checksums."
