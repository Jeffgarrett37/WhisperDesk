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
    --disable-build-servers `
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

# org.k2fsa.sherpa.onnx.runtime.win-x64 ships runtimes/win-x64/native/*.dll inside the nupkg, but a
# `dotnet publish --runtime win-x64` flattens that RID-native asset group straight into the publish
# root next to the executable (verified empirically; there is no nested `runtimes\win-x64\native`
# directory in the output), unlike Whisper.net's own custom-targets layout under `runtimes\win-x64\`.
$sherpaNativeFiles = @(
    'onnxruntime.dll',
    'sherpa-onnx-c-api.dll'
)
foreach ($nativeFile in $sherpaNativeFiles) {
    $nativePath = Join-Path $publishDir $nativeFile
    if (-not (Test-Path -LiteralPath $nativePath -PathType Leaf)) {
        throw "The win-x64 speaker-diarization native dependency is missing: '$nativePath'."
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

# Confirm the published native runtime actually loads, under the exact runtime and native
# layout that ships. The self-contained app's headless --probe-runtime mode reports both
# WhisperFactory.GetRuntimeInfo() and RuntimeOptions.LoadedLibrary. It runs from a throwaway
# copy so nothing holds a handle on the real publish directory during the archive step (a
# reflection load in this PowerShell host would both fail to bind the net10 assembly and lock
# the output files for this process's lifetime).
$runtimeInfo = $null
$loadedLibrary = $null
$probeDir = Join-Path ([System.IO.Path]::GetTempPath()) ("whisperdesk-probe-" + [System.Guid]::NewGuid().ToString('N'))
$probeOutput = Join-Path $probeDir 'runtime-probe.txt'
Copy-Item -LiteralPath $publishDir -Destination $probeDir -Recurse -Force
try {
    $probe = Start-Process -FilePath (Join-Path $probeDir 'WhisperDesk.App.exe') `
        -ArgumentList @('--probe-runtime', $probeOutput) `
        -WorkingDirectory $probeDir -NoNewWindow -Wait -PassThru
    if (-not (Test-Path -LiteralPath $probeOutput -PathType Leaf)) {
        throw "The packaged Whisper runtime probe produced no output (exit code $($probe.ExitCode))."
    }

    $probeResult = @{}
    foreach ($line in (Get-Content -LiteralPath $probeOutput)) {
        $separator = $line.IndexOf('=')
        if ($separator -ge 1) {
            $probeResult[$line.Substring(0, $separator)] = $line.Substring($separator + 1)
        }
    }
    if ($probe.ExitCode -ne 0 -or $probeResult['status'] -ne 'ok') {
        throw "The published Whisper native runtime could not be loaded: $($probeResult['error'])"
    }

    $runtimeInfo = $probeResult['runtimeInfo']
    $loadedLibrary = $probeResult['loadedLibrary']
}
finally {
    for ($cleanupAttempt = 0; $cleanupAttempt -lt 5; $cleanupAttempt++) {
        try {
            Remove-Item -LiteralPath $probeDir -Recurse -Force -ErrorAction Stop
            break
        }
        catch {
            Start-Sleep -Seconds 2
        }
    }
}

if ([string]::IsNullOrWhiteSpace($runtimeInfo)) {
    throw "Whisper.net loaded without returning native runtime information."
}

Write-Host "Whisper runtime: $runtimeInfo"
Write-Host "Whisper loaded library: $loadedLibrary"

if (Test-Path -LiteralPath $portableZip) {
    Remove-Item -LiteralPath $portableZip -Force
}

$archiveAttempt = 0
while ($true) {
    try {
        Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $portableZip -CompressionLevel Optimal -Force
        break
    }
    catch [System.IO.IOException] {
        $archiveAttempt++
        if ($archiveAttempt -ge 5) {
            throw
        }
        Write-Host "Archive step retrying after a transient file lock ($archiveAttempt/5)…"
        Start-Sleep -Seconds 2
    }
}

$publishBytes = (Get-ChildItem -LiteralPath $publishDir -Recurse -File | Measure-Object -Property Length -Sum).Sum
$zipBytes = (Get-Item -LiteralPath $portableZip).Length
Write-Host ("Publish folder: {0:N2} MiB ({1:N0} bytes)" -f ($publishBytes / 1MB), $publishBytes)
Write-Host ("Portable ZIP:  {0:N2} MiB ({1:N0} bytes)" -f ($zipBytes / 1MB), $zipBytes)
Write-Host "Created '$portableZip'."
