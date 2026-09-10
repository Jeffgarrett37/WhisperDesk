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
$localDotnet = Join-Path $repoRoot '.dotnet\dotnet.exe'
$dotnetCommand = if (Test-Path -LiteralPath $localDotnet -PathType Leaf) {
    $localDotnet
}
else {
    (Get-Command dotnet -ErrorAction SilentlyContinue).Source
}
$project = Join-Path $repoRoot 'src\WhisperDesk.App\WhisperDesk.App.csproj'
$publishDir = Join-Path $repoRoot 'artifacts\publish\win-x64'
$distDir = Join-Path $repoRoot 'artifacts\dist'
$portableZip = Join-Path $distDir "WhisperDesk-$version-win-x64-portable.zip"

if ([string]::IsNullOrWhiteSpace($dotnetCommand)) {
    throw "The .NET SDK was not found. Install the SDK pinned by global.json."
}

if (Test-Path -LiteralPath $publishDir) {
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}

New-Item -ItemType Directory -Path $publishDir -Force | Out-Null
New-Item -ItemType Directory -Path $distDir -Force | Out-Null

& $dotnetCommand publish $project `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    --output $publishDir `
    -p:DebugSymbols=false `
    -p:DebugType=None
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$whisperRuntimeDir = Join-Path $publishDir 'runtimes\win-x64'
$whisperNativeFiles = @(
    'whisper.dll',
    'ggml-whisper.dll',
    'ggml-base-whisper.dll',
    'ggml-cpu-whisper.dll'
)
foreach ($nativeFile in $whisperNativeFiles) {
    $nativePath = Join-Path $whisperRuntimeDir $nativeFile
    if (-not (Test-Path -LiteralPath $nativePath -PathType Leaf)) {
        throw "The win-x64 Whisper native dependency is missing: '$nativePath'."
    }
}

$vulkanRuntimeDir = Join-Path $publishDir 'runtimes\vulkan\win-x64'
$vulkanNativeFiles = @(
    'whisper.dll',
    'ggml-whisper.dll',
    'ggml-base-whisper.dll',
    'ggml-cpu-whisper.dll',
    'ggml-vulkan-whisper.dll'
)
foreach ($nativeFile in $vulkanNativeFiles) {
    $nativePath = Join-Path $vulkanRuntimeDir $nativeFile
    if (-not (Test-Path -LiteralPath $nativePath -PathType Leaf)) {
        throw "The win-x64 Vulkan native dependency is missing: '$nativePath'."
    }
}

$forbiddenRuntimeDirectories = @(
    (Join-Path $publishDir 'runtimes\win-arm64'),
    (Join-Path $publishDir 'runtimes\win-x86'),
    (Join-Path $publishDir 'runtimes\vulkan\linux-x64')
)
foreach ($forbiddenDirectory in $forbiddenRuntimeDirectories) {
    if (Test-Path -LiteralPath $forbiddenDirectory) {
        Remove-Item -LiteralPath $forbiddenDirectory -Recurse -Force
    }
}

$appExecutable = Join-Path $publishDir 'WhisperDesk.App.exe'
if (-not (Test-Path -LiteralPath $appExecutable -PathType Leaf)) {
    throw "Required publish output is missing: '$appExecutable'."
}

foreach ($forbiddenDirectory in $forbiddenRuntimeDirectories) {
    if (Test-Path -LiteralPath $forbiddenDirectory) {
        throw "Unexpected non-x64 runtime directory found: '$forbiddenDirectory'."
    }
}

$forbiddenFiles = @(
    Get-ChildItem -LiteralPath $publishDir -Recurse -File | Where-Object {
        $_.Extension -in @('.pdb', '.xml', '.bin', '.ggml', '.gguf') -or
        $_.Name -like 'appsettings*.json'
    }
)
if ($forbiddenFiles.Count -gt 0) {
    $forbiddenList = ($forbiddenFiles.FullName | Sort-Object) -join [Environment]::NewLine
    throw "Forbidden files were found in the publish output:$([Environment]::NewLine)$forbiddenList"
}

Push-Location $publishDir
try {
    Add-Type -Path (Join-Path $publishDir 'Whisper.net.dll')
    $runtimeInfo = [Whisper.net.WhisperFactory]::GetRuntimeInfo()
    $loadedLibrary = [Whisper.net.LibraryLoader.RuntimeOptions]::LoadedLibrary
    if ([string]::IsNullOrWhiteSpace($runtimeInfo)) {
        throw "Whisper.net loaded without returning native runtime information."
    }
}
catch {
    throw "The published Whisper native runtime could not be loaded: $($_.Exception.Message)"
}
finally {
    Pop-Location
}

Write-Host "Whisper runtime: $runtimeInfo"
Write-Host "Whisper loaded library: $loadedLibrary"

if (Test-Path -LiteralPath $portableZip) {
    Remove-Item -LiteralPath $portableZip -Force
}

Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $portableZip -CompressionLevel Optimal

$publishBytes = (Get-ChildItem -LiteralPath $publishDir -Recurse -File | Measure-Object -Property Length -Sum).Sum
$zipBytes = (Get-Item -LiteralPath $portableZip).Length
Write-Host ("Publish folder: {0:N2} MiB ({1:N0} bytes)" -f ($publishBytes / 1MB), $publishBytes)
Write-Host ("Portable ZIP:  {0:N2} MiB ({1:N0} bytes)" -f ($zipBytes / 1MB), $zipBytes)
Write-Host "Created '$portableZip'."
