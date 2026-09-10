[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$iscc = $null
if (-not [string]::IsNullOrWhiteSpace($env:ISCC) -and (Test-Path -LiteralPath $env:ISCC -PathType Leaf)) {
    $iscc = $env:ISCC
}

if ($null -eq $iscc) {
    $isccCommand = Get-Command iscc -ErrorAction SilentlyContinue
    if ($null -ne $isccCommand) {
        $iscc = $isccCommand.Source
    }
}

if ($null -eq $iscc) {
    $knownPaths = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe')
    )
    $iscc = $knownPaths | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}

if (-not [string]::IsNullOrWhiteSpace($iscc)) {
    Write-Host "Inno Setup compiler found at '$iscc'."
    exit 0
}

choco install innosetup -y --no-progress
if ($LASTEXITCODE -ne 0) {
    throw "Chocolatey failed with exit code $LASTEXITCODE."
}

Write-Host 'Inno Setup installed successfully.'
