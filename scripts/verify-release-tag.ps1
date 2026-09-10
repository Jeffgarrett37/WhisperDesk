[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Tag
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$propsPath = Join-Path $repoRoot 'Directory.Build.props'
$props = [xml](Get-Content -Raw -LiteralPath $propsPath)
$versionNode = $props.SelectSingleNode('//Version')
if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
    throw "Directory.Build.props does not contain a non-empty <Version> element."
}

$version = $versionNode.InnerText.Trim()
$expectedTag = "v$version"
if ($Tag -cne $expectedTag) {
    throw "Release tag '$Tag' does not match the canonical application version. Expected '$expectedTag'."
}

Write-Host "Release tag '$Tag' matches the canonical application version."
