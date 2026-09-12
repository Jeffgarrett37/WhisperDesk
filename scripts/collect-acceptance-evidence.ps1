[CmdletBinding()]
param(
    [string]$DataRoot = (Join-Path $env:LOCALAPPDATA 'WhisperDesk'),
    [string]$OutputPath,
    [string[]]$RecordingId,
    [double]$ToleranceSeconds = 0.5
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $repoRoot (Join-Path 'artifacts\acceptance' (Get-Date -Format 'yyyyMMdd-HHmmss'))
}
$outputFullPath = [System.IO.Path]::GetFullPath($OutputPath)
$docsPath = [System.IO.Path]::GetFullPath((Join-Path $repoRoot 'docs')).TrimEnd([System.IO.Path]::DirectorySeparatorChar) + [System.IO.Path]::DirectorySeparatorChar
if (($outputFullPath.TrimEnd([System.IO.Path]::DirectorySeparatorChar) + [System.IO.Path]::DirectorySeparatorChar).StartsWith($docsPath, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Acceptance evidence must not be written under docs. Use the gitignored artifacts tree.'
}
[System.IO.Directory]::CreateDirectory($outputFullPath) | Out-Null

try {
    $os = Get-CimInstance Win32_OperatingSystem -ErrorAction Stop
    $osCaption = $os.Caption
    $osBuild = $os.BuildNumber
}
catch {
    $osCaption = [System.Environment]::OSVersion.VersionString
    $osBuild = [System.Environment]::OSVersion.Version.Build.ToString()
}
$dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
$runtimes = @()
if ($null -ne $dotnetCommand) {
    $runtimes = @(& $dotnetCommand.Source --list-runtimes 2>$null)
}
$desktopRuntimes = @($runtimes | Where-Object { $_ -like 'Microsoft.WindowsDesktop.App *' })
$appExecutables = New-Object 'System.Collections.Generic.List[object]'
$searchRoots = @((Join-Path $env:LOCALAPPDATA 'Programs'), $DataRoot) | Select-Object -Unique
foreach ($searchRoot in $searchRoots) {
    if (Test-Path -LiteralPath $searchRoot -PathType Container) {
        foreach ($app in Get-ChildItem -LiteralPath $searchRoot -Filter 'WhisperDesk.App.exe' -File -Recurse -ErrorAction SilentlyContinue) {
            $appExecutables.Add([pscustomobject]@{ path=$app.FullName; productVersion=$app.VersionInfo.ProductVersion })
        }
    }
}
$environment = [pscustomobject]@{
    osCaption = $osCaption; osBuild = $osBuild; architecture = $env:PROCESSOR_ARCHITECTURE
    powerShellVersion = $PSVersionTable.PSVersion.ToString()
    dotnetCommandPresent = ($null -ne $dotnetCommand)
    desktopRuntimePresent = ($desktopRuntimes.Count -gt 0)
    desktopRuntimes = $desktopRuntimes
    applications = @($appExecutables | ForEach-Object { $_ })
}

$recordingRoot = Join-Path $DataRoot 'Recordings'
$recordingDirectories = @()
if (Test-Path -LiteralPath $recordingRoot -PathType Container) {
    if ($null -eq $RecordingId -or $RecordingId.Count -eq 0) {
        $recordingDirectories = @(Get-ChildItem -LiteralPath $recordingRoot -Directory | Sort-Object Name)
    }
    else {
        $recordingDirectories = @($RecordingId | ForEach-Object {
            $candidate = Join-Path $recordingRoot $_
            if (-not (Test-Path -LiteralPath $candidate -PathType Container)) { throw "Recording folder '$candidate' does not exist." }
            Get-Item -LiteralPath $candidate
        })
    }
}
$recordings = New-Object 'System.Collections.Generic.List[object]'
foreach ($directory in $recordingDirectories) {
    $recordingOutput = Join-Path $outputFullPath (Join-Path 'recordings' $directory.Name)
    [System.IO.Directory]::CreateDirectory($recordingOutput) | Out-Null
    $metadataPath = Join-Path $directory.FullName 'recording.json'
    if (Test-Path -LiteralPath $metadataPath -PathType Leaf) {
        # Copy recording.json field-by-field rather than as a raw file so free-form recording
        # tags (user content, like transcript text) never land in the evidence tree.
        $metadataForEvidence = Get-Content -LiteralPath $metadataPath -Raw | ConvertFrom-Json
        if ($null -ne $metadataForEvidence -and $metadataForEvidence.PSObject.Properties.Match('tags').Count -gt 0) {
            $metadataForEvidence.PSObject.Properties.Remove('tags')
        }
        $metadataJson = $metadataForEvidence | ConvertTo-Json -Depth 10
        [System.IO.File]::WriteAllText((Join-Path $recordingOutput 'recording.json'), $metadataJson, [System.Text.UTF8Encoding]::new($false))
    }
    $verificationPath = Join-Path $recordingOutput 'verification.json'
    $verificationText = & (Join-Path $PSScriptRoot 'verify-recording.ps1') -Path $directory.FullName -ToleranceSeconds $ToleranceSeconds -Json
    $verificationExitCode = $LASTEXITCODE
    if (-not [string]::IsNullOrWhiteSpace(($verificationText -join ''))) {
        [System.IO.File]::WriteAllText($verificationPath, ($verificationText -join [Environment]::NewLine), [System.Text.UTF8Encoding]::new($false))
    }
    $recordings.Add([pscustomobject]@{ id=$directory.Name; path=$directory.FullName; verificationExitCode=$verificationExitCode; verificationFile=(Join-Path 'recordings' (Join-Path $directory.Name 'verification.json')) })
}

$logErrors = New-Object 'System.Collections.Generic.List[object]'
$logsRoot = Join-Path $DataRoot 'Logs'
if (Test-Path -LiteralPath $logsRoot -PathType Container) {
    foreach ($logFile in Get-ChildItem -LiteralPath $logsRoot -Filter 'whisperdesk-*.jsonl' -File) {
        foreach ($line in [System.IO.File]::ReadLines($logFile.FullName)) {
            try { $entry = $line | ConvertFrom-Json } catch { continue }
            $level = [string]$entry.Level
            if ($level -notin @('Error','Fatal')) { continue }
            $timestamp = if ($null -ne $entry.Timestamp) { $entry.Timestamp } elseif ($null -ne $entry.'@t') { $entry.'@t' } else { $null }
            $message = if ($null -ne $entry.Message) { $entry.Message } elseif ($null -ne $entry.RenderedMessage) { $entry.RenderedMessage } elseif ($null -ne $entry.'@m') { $entry.'@m' } else { $null }
            $exception = if ($null -ne $entry.Exception) { $entry.Exception } elseif ($null -ne $entry.'@x') { $entry.'@x' } else { $null }
            $logErrors.Add([pscustomobject]@{ timestamp=$timestamp; level=$level; message=$message; exception=$exception })
        }
    }
}
$models = New-Object 'System.Collections.Generic.List[object]'
$modelsRoot = Join-Path $DataRoot 'Models'
if (Test-Path -LiteralPath $modelsRoot -PathType Container) {
    foreach ($model in Get-ChildItem -LiteralPath $modelsRoot -File | Sort-Object Name) { $models.Add([pscustomobject]@{ file=$model.Name; bytes=$model.Length }) }
}

$summary = [pscustomobject]@{
    collectedAt=(Get-Date).ToString('o')
    dataRoot=[System.IO.Path]::GetFullPath($DataRoot)
    environment=$environment
    recordings=@($recordings | ForEach-Object { $_ })
    logs=[pscustomobject]@{ errorCount=$logErrors.Count; errors=@($logErrors | ForEach-Object { $_ }) }
    models=@($models | ForEach-Object { $_ })
}
$jsonPath = Join-Path $outputFullPath 'summary.json'
[System.IO.File]::WriteAllText($jsonPath, ($summary | ConvertTo-Json -Depth 10), [System.Text.UTF8Encoding]::new($false))
$runtimeText = if ($environment.desktopRuntimePresent) { $environment.desktopRuntimes -join '; ' } else { 'ABSENT (no Microsoft.WindowsDesktop.App runtime found, or dotnet is unavailable)' }
$markdown = New-Object 'System.Collections.Generic.List[string]'
$markdown.Add('# WhisperDesk acceptance evidence summary')
$markdown.Add(''); $markdown.Add("Collected: $($summary.collectedAt)"); $markdown.Add("Data root: $($summary.dataRoot)")
$markdown.Add(''); $markdown.Add('## Environment'); $markdown.Add('')
$markdown.Add("- OS: $($environment.osCaption), build $($environment.osBuild), $($environment.architecture)")
$markdown.Add("- Windows PowerShell: $($environment.powerShellVersion)"); $markdown.Add("- .NET Desktop Runtime: $runtimeText")
$markdown.Add("- WhisperDesk executables found: $($environment.applications.Count)")
$markdown.Add(''); $markdown.Add('## Recordings'); $markdown.Add('')
if ($recordings.Count -eq 0) { $markdown.Add('- None found.') } else { foreach ($recording in $recordings) { $markdown.Add("- $($recording.id): verifier exit $($recording.verificationExitCode)") } }
$markdown.Add(''); $markdown.Add('## Logs and models'); $markdown.Add('')
$markdown.Add("- Error/Fatal log entries: $($logErrors.Count)"); $markdown.Add("- Model files: $($models.Count)")
[System.IO.File]::WriteAllLines((Join-Path $outputFullPath 'summary.md'), $markdown, [System.Text.UTF8Encoding]::new($false))
Write-Output $outputFullPath
