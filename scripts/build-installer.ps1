[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$propsPath = Join-Path $repoRoot 'Directory.Build.props'
$props = [xml](Get-Content -Raw -LiteralPath $propsPath)
$versionNode = $props.SelectSingleNode('//Version')
if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
    throw "Directory.Build.props does not contain a non-empty <Version> element."
}

$version = $versionNode.InnerText.Trim()
$numeric = ($version -split '-')[0]
while (($numeric -split '\.').Count -lt 4) {
    $numeric += '.0'
}

if ($numeric -notmatch '^\d+\.\d+\.\d+\.\d+$') {
    throw "Version '$version' cannot be converted to a four-part numeric Windows version."
}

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
    $isccCandidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
        'C:\Program Files\Inno Setup 6\ISCC.exe'
    )
    $iscc = $isccCandidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}

if ([string]::IsNullOrWhiteSpace($iscc)) {
    throw "Inno Setup 6 was not found. Install it with: winget install --id JRSoftware.InnoSetup --accept-source-agreements --accept-package-agreements"
}

$publishScript = Join-Path $repoRoot 'scripts\publish.ps1'
& $publishScript

$publishDir = Join-Path $repoRoot 'artifacts\publish\win-x64'
if (-not (Test-Path -LiteralPath $publishDir -PathType Container)) {
    throw "Publish output was not found at '$publishDir' after running scripts\publish.ps1."
}

$appExecutable = Join-Path $publishDir 'WhisperDesk.App.exe'
if (-not (Test-Path -LiteralPath $appExecutable -PathType Leaf)) {
    throw "The refreshed publish is missing '$appExecutable'."
}

$productVersion = (Get-Item -LiteralPath $appExecutable).VersionInfo.ProductVersion
if ($productVersion -ne $version -and $productVersion -notlike "$version+*") {
    throw "Published application version '$productVersion' does not match '$version'."
}

$distDir = Join-Path $repoRoot 'artifacts\dist'
New-Item -ItemType Directory -Path $distDir -Force | Out-Null
$installerScript = Join-Path $repoRoot 'installer\WhisperDesk.iss'

& $iscc "/DAppVersion=$version" "/DAppVersionNumeric=$numeric" "/DSourceDir=$publishDir" "/O$distDir" $installerScript
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
}

$installerPath = Join-Path $distDir "WhisperDesk-Setup-$version.exe"
if (-not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
    throw "Inno Setup reported success, but the expected installer was not found at '$installerPath'."
}

$installerBytes = (Get-Item -LiteralPath $installerPath).Length
Write-Host ("Installer: {0:N2} MiB ({1:N0} bytes)" -f ($installerBytes / 1MB), $installerBytes)
Write-Host "Created '$installerPath'."
