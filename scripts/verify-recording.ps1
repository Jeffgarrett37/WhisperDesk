[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Path,
    [double]$ToleranceSeconds = 0.5,
    [double]$SilenceThresholdDb = -60,
    [switch]$Json
)

$ErrorActionPreference = 'Stop'

# Canonical persisted format from AGENTS.md, "Audio decisions that must be preserved".
$ExpectedSampleRate = 48000
$ExpectedChannels = 2
$ExpectedBitsPerSample = 32
$ExpectedFloatSubFormat = [Guid]'00000003-0000-0010-8000-00aa00389b71'

$checks = New-Object 'System.Collections.Generic.List[object]'
$tracks = New-Object 'System.Collections.Generic.List[object]'

function Add-Check {
    param([string]$Name, [string]$Status, [string]$Message, [object]$Values = $null)
    $checks.Add([pscustomobject]@{ name = $Name; status = $Status; message = $Message; values = $Values })
}

function Resolve-RecordingFile {
    param([string]$RecordingPath, [string]$FileName)
    if ([System.IO.Path]::IsPathRooted($FileName)) { return [System.IO.Path]::GetFullPath($FileName) }
    return [System.IO.Path]::GetFullPath((Join-Path $RecordingPath $FileName))
}

function Get-DecimatedAnalysis {
    param([string]$FilePath)

    $stream = [System.IO.File]::Open($FilePath, 'Open', 'Read', 'ReadWrite')
    $reader = New-Object System.IO.BinaryReader($stream)
    try {
        if ($stream.Length -lt 12 -or [Text.Encoding]::ASCII.GetString($reader.ReadBytes(4)) -ne 'RIFF') {
            throw 'Missing RIFF header.'
        }
        $null = $reader.ReadUInt32()
        if ([Text.Encoding]::ASCII.GetString($reader.ReadBytes(4)) -ne 'WAVE') { throw 'Missing WAVE signature.' }

        $formatTag = 0; $sampleRate = 0; $channels = 0; $bits = 0; $blockAlign = 0
        $subFormat = [Guid]::Empty; $dataOffset = -1L; $declaredDataBytes = -1L
        while ($stream.Position + 8 -le $stream.Length) {
            $chunkId = [Text.Encoding]::ASCII.GetString($reader.ReadBytes(4))
            $chunkSize = [int64]$reader.ReadUInt32()
            $payload = $stream.Position
            if ($chunkId -eq 'fmt ') {
                if ($chunkSize -lt 16) { throw 'The fmt chunk is too short.' }
                $formatTag = $reader.ReadUInt16(); $channels = $reader.ReadUInt16(); $sampleRate = $reader.ReadUInt32()
                $null = $reader.ReadUInt32(); $blockAlign = $reader.ReadUInt16(); $bits = $reader.ReadUInt16()
                if ($formatTag -eq 0xFFFE -and $chunkSize -ge 40) {
                    $stream.Position = $payload + 24
                    $subFormat = New-Object Guid (,$reader.ReadBytes(16))
                }
            }
            elseif ($chunkId -eq 'data') {
                $dataOffset = $payload; $declaredDataBytes = $chunkSize; break
            }
            $stream.Position = $payload + $chunkSize + ($chunkSize % 2)
        }
        if ($dataOffset -lt 0 -or $formatTag -eq 0) { throw 'Required fmt or data chunk is missing.' }

        $available = [Math]::Max(0L, $stream.Length - $dataOffset)
        $actualDataBytes = [Math]::Min($declaredDataBytes, $available)
        $headerMatches = ($declaredDataBytes -le $available)
        $tailStart = $dataOffset + $declaredDataBytes + ($declaredDataBytes % 2)
        if ($headerMatches -and $tailStart -lt $stream.Length) {
            $position = $tailStart; $validTail = $true
            $knownTrailingChunks = @('LIST','JUNK','fact','bext','iXML','cue ','smpl','id3 ')
            while ($position -lt $stream.Length) {
                if ($position + 8 -gt $stream.Length) { $validTail = $false; break }
                $stream.Position = $position
                $id = [Text.Encoding]::ASCII.GetString($reader.ReadBytes(4)); $size = [int64]$reader.ReadUInt32()
                if ($knownTrailingChunks -notcontains $id) { $validTail = $false; break }
                $position += 8 + $size + ($size % 2)
                if ($position -gt $stream.Length) { $validTail = $false; break }
            }
            if (-not $validTail) { $headerMatches = $false; $actualDataBytes = $available }
        }
        elseif ($declaredDataBytes -gt $available) { $headerMatches = $false; $actualDataBytes = $available }

        $frameCount = if ($blockAlign -gt 0) { [Math]::Floor($actualDataBytes / $blockAlign) } else { 0 }
        $maxFrames = 2000000L; $edgeFrames = [Math]::Min([int64]($sampleRate * 2), $frameCount)
        $sampleFrames = New-Object 'System.Collections.Generic.List[long]'
        for ($i = 0L; $i -lt $edgeFrames; $i++) { $sampleFrames.Add($i) }
        $middleStart = $edgeFrames; $middleEnd = [Math]::Max($middleStart, $frameCount - $edgeFrames)
        $remaining = [Math]::Max(0L, $maxFrames - (2 * $edgeFrames)); $blockFrames = 256L
        $blocks = if ($remaining -gt 0) { [Math]::Max(1L, [Math]::Floor($remaining / $blockFrames)) } else { 0L }
        if ($middleEnd -gt $middleStart -and $blocks -gt 0) {
            $stride = [Math]::Max($blockFrames, [Math]::Floor(($middleEnd - $middleStart) / $blocks))
            for ($start = $middleStart; $start -lt $middleEnd; $start += $stride) {
                $take = [Math]::Min($blockFrames, $middleEnd - $start)
                for ($i = 0L; $i -lt $take; $i++) { $sampleFrames.Add($start + $i) }
            }
        }
        $lastStart = [Math]::Max($edgeFrames, $frameCount - $edgeFrames)
        for ($i = $lastStart; $i -lt $frameCount; $i++) { $sampleFrames.Add($i) }

        $peak = 0.0; $sumSquares = 0.0; $sampleCount = 0L
        foreach ($frame in $sampleFrames) {
            $stream.Position = $dataOffset + ($frame * $blockAlign)
            $bytes = $reader.ReadBytes($blockAlign)
            for ($channel = 0; $channel -lt $channels; $channel++) {
                $value = [BitConverter]::ToSingle($bytes, $channel * 4)
                $absolute = [Math]::Abs([double]$value)
                if ($absolute -gt $peak) { $peak = $absolute }
                $sumSquares += ([double]$value * [double]$value); $sampleCount++
            }
        }
        $rms = if ($sampleCount -gt 0) { [Math]::Sqrt($sumSquares / $sampleCount) } else { 0.0 }
        [pscustomobject]@{
            FormatTag = $formatTag; SubFormat = $subFormat; SampleRate = $sampleRate; Channels = $channels
            BitsPerSample = $bits; BlockAlign = $blockAlign; DeclaredDataBytes = $declaredDataBytes
            ActualDataBytes = $actualDataBytes; HeaderMatches = $headerMatches; Frames = $frameCount
            Peak = $peak; Rms = $rms; Estimated = $true
        }
    }
    finally { $reader.Dispose(); $stream.Dispose() }
}

$analyzerSource = @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace WhisperDeskAcceptance {
    public sealed class WavResult {
        public ushort FormatTag; public Guid SubFormat; public int SampleRate; public ushort Channels;
        public ushort BitsPerSample; public ushort BlockAlign; public long DeclaredDataBytes;
        public long ActualDataBytes; public bool HeaderMatches; public long Frames;
        public double Peak; public double Rms; public bool Estimated;
    }

    public static class WavAnalyzer {
        private static readonly HashSet<string> TrailingChunks = new HashSet<string>(StringComparer.Ordinal) {
            "LIST", "JUNK", "fact", "bext", "iXML", "cue ", "smpl", "id3 "
        };

        public static WavResult Analyze(string path) {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1024 * 1024, FileOptions.SequentialScan))
            using (var reader = new BinaryReader(stream, Encoding.ASCII)) {
                if (stream.Length < 12 || FourCC(reader) != "RIFF") throw new InvalidDataException("Missing RIFF header.");
                reader.ReadUInt32();
                if (FourCC(reader) != "WAVE") throw new InvalidDataException("Missing WAVE signature.");
                ushort tag = 0, channels = 0, bits = 0, align = 0; int rate = 0; Guid sub = Guid.Empty;
                long dataOffset = -1, declared = -1;
                while (stream.Position + 8 <= stream.Length) {
                    string id = FourCC(reader); long size = reader.ReadUInt32(); long payload = stream.Position;
                    if (id == "fmt ") {
                        if (size < 16) throw new InvalidDataException("The fmt chunk is too short.");
                        tag = reader.ReadUInt16(); channels = reader.ReadUInt16(); rate = reader.ReadInt32();
                        reader.ReadUInt32(); align = reader.ReadUInt16(); bits = reader.ReadUInt16();
                        if (tag == 0xFFFE && size >= 40) { stream.Position = payload + 24; sub = new Guid(reader.ReadBytes(16)); }
                    } else if (id == "data") { dataOffset = payload; declared = size; break; }
                    stream.Position = payload + size + (size & 1);
                }
                if (dataOffset < 0 || tag == 0) throw new InvalidDataException("Required fmt or data chunk is missing.");
                long available = Math.Max(0, stream.Length - dataOffset);
                long actual = Math.Min(declared, available); bool headerMatches = declared <= available;
                long tail = dataOffset + declared + (declared & 1);
                if (headerMatches && tail < stream.Length) {
                    long position = tail; bool validTail = true;
                    while (position < stream.Length) {
                        if (position + 8 > stream.Length) { validTail = false; break; }
                        stream.Position = position; string id = FourCC(reader); long size = reader.ReadUInt32();
                        if (!TrailingChunks.Contains(id)) { validTail = false; break; }
                        position += 8 + size + (size & 1);
                        if (position > stream.Length) { validTail = false; break; }
                    }
                    if (!validTail) { headerMatches = false; actual = available; }
                } else if (declared > available) { headerMatches = false; actual = available; }

                long frames = align == 0 ? 0 : actual / align; long samples = frames * channels;
                stream.Position = dataOffset; byte[] buffer = new byte[1024 * 1024];
                long bytesRemaining = frames * align, sampleCount = 0; double peak = 0, squares = 0;
                while (bytesRemaining > 0) {
                    int wanted = (int)Math.Min(buffer.Length, bytesRemaining); int read = stream.Read(buffer, 0, wanted);
                    if (read == 0) break;
                    int usable = read - (read % 4);
                    for (int offset = 0; offset < usable; offset += 4) {
                        float value = BitConverter.ToSingle(buffer, offset); double absolute = Math.Abs((double)value);
                        if (absolute > peak) peak = absolute; squares += (double)value * value; sampleCount++;
                    }
                    bytesRemaining -= read;
                }
                return new WavResult { FormatTag = tag, SubFormat = sub, SampleRate = rate, Channels = channels,
                    BitsPerSample = bits, BlockAlign = align, DeclaredDataBytes = declared, ActualDataBytes = actual,
                    HeaderMatches = headerMatches, Frames = frames, Peak = peak,
                    Rms = sampleCount == 0 ? 0 : Math.Sqrt(squares / sampleCount), Estimated = false };
            }
        }
        private static string FourCC(BinaryReader reader) { return Encoding.ASCII.GetString(reader.ReadBytes(4)); }
    }
}
'@

try {
    if ($ToleranceSeconds -lt 0) { throw 'ToleranceSeconds cannot be negative.' }
    $recordingPath = [System.IO.Path]::GetFullPath($Path)
    if (-not (Test-Path -LiteralPath $recordingPath -PathType Container)) { throw "Recording folder '$recordingPath' does not exist." }
    $metadataPath = Join-Path $recordingPath 'recording.json'
    if (-not (Test-Path -LiteralPath $metadataPath -PathType Leaf)) { throw "Metadata file '$metadataPath' does not exist." }
    try { $metadata = Get-Content -LiteralPath $metadataPath -Raw | ConvertFrom-Json }
    catch { throw "Metadata file '$metadataPath' is not valid JSON: $($_.Exception.Message)" }

    if ($metadata.state -eq 'Completed') { Add-Check 'Metadata' 'PASS' 'recording.json parsed and state is Completed.' }
    else { Add-Check 'Metadata' 'FAIL' "Expected state Completed; found '$($metadata.state)'." }
    if ($metadata.recovered) { Add-Check 'Recovery' 'INFO' 'Metadata marks this recording as recovered.' @{ recovered = $true } }
    foreach ($metadataError in @($metadata.errors)) {
        if ($null -ne $metadataError) { Add-Check 'MetadataError' 'INFO' ([string]$metadataError) }
    }

    $references = New-Object 'System.Collections.Generic.List[object]'
    if ($metadata.microphone.enabled) {
        if ([string]::IsNullOrWhiteSpace([string]$metadata.microphone.file)) { Add-Check 'FilesPresent' 'FAIL' 'Enabled microphone has no file reference.' }
        else { $references.Add([pscustomobject]@{ kind='microphone'; file=[string]$metadata.microphone.file; enabled=$true }) }
    }
    elseif (-not [string]::IsNullOrWhiteSpace([string]$metadata.microphone.file)) { $references.Add([pscustomobject]@{ kind='microphone'; file=[string]$metadata.microphone.file; enabled=$false }) }
    $computerEnabled = $metadata.computerAudio.mode -ne 'None'
    if ($computerEnabled) {
        if ([string]::IsNullOrWhiteSpace([string]$metadata.computerAudio.file)) { Add-Check 'FilesPresent' 'FAIL' 'Enabled computer audio has no file reference.' }
        else { $references.Add([pscustomobject]@{ kind='computer'; file=[string]$metadata.computerAudio.file; enabled=$true }) }
    }
    elseif (-not [string]::IsNullOrWhiteSpace([string]$metadata.computerAudio.file)) { $references.Add([pscustomobject]@{ kind='computer'; file=[string]$metadata.computerAudio.file; enabled=$false }) }
    if (-not [string]::IsNullOrWhiteSpace([string]$metadata.mixFile)) { $references.Add([pscustomobject]@{ kind='mix'; file=[string]$metadata.mixFile; enabled=$true }) }
    else { Add-Check 'FilesPresent' 'FAIL' 'Completed recording has no mixFile reference.' }
    if ($null -ne $metadata.importedAudio -and -not [string]::IsNullOrWhiteSpace([string]$metadata.importedAudio.managedFile)) {
        $references.Add([pscustomobject]@{ kind='imported'; file=[string]$metadata.importedAudio.managedFile; enabled=$true })
    }

    $referencedNames = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $existingReferences = New-Object 'System.Collections.Generic.List[object]'
    foreach ($reference in $references) {
        $null = $referencedNames.Add([System.IO.Path]::GetFileName($reference.file))
        $fullPath = Resolve-RecordingFile $recordingPath $reference.file
        if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) { Add-Check 'FilesPresent' 'FAIL' "Referenced $($reference.kind) file '$($reference.file)' is missing."; continue }
        $length = (Get-Item -LiteralPath $fullPath).Length
        if ($length -le 0) { Add-Check 'FilesPresent' 'FAIL' "Referenced $($reference.kind) file '$($reference.file)' is empty."; continue }
        if (-not $reference.enabled -and $reference.kind -in @('microphone','computer')) { Add-Check 'FilesPresent' 'FAIL' "Disabled $($reference.kind) source references '$($reference.file)'." }
        else { Add-Check 'FilesPresent' 'PASS' "Referenced $($reference.kind) file '$($reference.file)' exists and is non-empty." @{ bytes = $length } }
        $existingReferences.Add([pscustomobject]@{ reference=$reference; path=$fullPath })
    }
    foreach ($fixed in @(@{kind='microphone';name='mic.wav';enabled=[bool]$metadata.microphone.enabled}, @{kind='computer';name='computer.wav';enabled=[bool]$computerEnabled})) {
        $fixedPath = Join-Path $recordingPath $fixed.name
        if (-not $fixed.enabled -and (Test-Path -LiteralPath $fixedPath -PathType Leaf)) { Add-Check 'FilesPresent' 'FAIL' "Disabled $($fixed.kind) source file '$($fixed.name)' exists." }
    }
    foreach ($wav in Get-ChildItem -LiteralPath $recordingPath -Filter '*.wav' -File) {
        if (-not $referencedNames.Contains($wav.Name)) { Add-Check 'FilesPresent' 'INFO' "Unreferenced WAV '$($wav.Name)' exists." @{ bytes = $wav.Length } }
    }

    $fastAnalyzer = $true
    try { Add-Type -TypeDefinition $analyzerSource -Language CSharp -ErrorAction Stop }
    catch { $fastAnalyzer = $false; Add-Check 'Analyzer' 'INFO' "Fast analyzer compilation failed; level measurements are deterministic estimates: $($_.Exception.Message)" }

    $sourceTracks = New-Object 'System.Collections.Generic.List[object]'; $mixTrack = $null
    foreach ($entry in $existingReferences) {
        if ([System.IO.Path]::GetExtension($entry.path) -ne '.wav') { continue }
        try {
            $analysis = if ($fastAnalyzer) { [WhisperDeskAcceptance.WavAnalyzer]::Analyze($entry.path) } else { Get-DecimatedAnalysis $entry.path }
        }
        catch { Add-Check 'Format' 'FAIL' "Could not parse '$($entry.reference.file)': $($_.Exception.Message)"; continue }
        $isFloat = $analysis.FormatTag -eq 3 -or ($analysis.FormatTag -eq 0xFFFE -and $analysis.SubFormat -eq $ExpectedFloatSubFormat)
        $formatOk = $analysis.SampleRate -eq $ExpectedSampleRate -and $analysis.Channels -eq $ExpectedChannels -and $analysis.BitsPerSample -eq $ExpectedBitsPerSample -and $isFloat
        if ($formatOk) { Add-Check 'Format' 'PASS' "'$($entry.reference.file)' is 48 kHz stereo 32-bit IEEE float." }
        else { Add-Check 'Format' 'FAIL' "'$($entry.reference.file)' format is tag=$($analysis.FormatTag), $($analysis.SampleRate) Hz, $($analysis.Channels) channel(s), $($analysis.BitsPerSample)-bit." }
        if ($analysis.HeaderMatches) { Add-Check 'HeaderIntegrity' 'PASS' "'$($entry.reference.file)' data size matches bytes on disk." @{ dataBytes=$analysis.ActualDataBytes } }
        else { Add-Check 'HeaderIntegrity' 'FAIL' "'$($entry.reference.file)' declares $($analysis.DeclaredDataBytes) data bytes but contains $($analysis.ActualDataBytes)." }

        $seconds = if ($analysis.SampleRate -gt 0) { [double]$analysis.Frames / $analysis.SampleRate } else { 0.0 }
        $peakDb = if ($analysis.Peak -gt 0) { 20.0 * [Math]::Log10($analysis.Peak) } else { $null }
        $rmsDb = if ($analysis.Rms -gt 0) { 20.0 * [Math]::Log10($analysis.Rms) } else { $null }
        $track = [pscustomobject]@{ file=$entry.reference.file; kind=$entry.reference.kind; seconds=$seconds; frames=[int64]$analysis.Frames; sampleRate=[int]$analysis.SampleRate; channels=[int]$analysis.Channels; peakDb=$peakDb; rmsDb=$rmsDb; estimated=[bool]$analysis.Estimated }
        $tracks.Add($track)
        if ($entry.reference.kind -in @('microphone','computer') -and $entry.reference.enabled) { $sourceTracks.Add($track) }
        if ($entry.reference.kind -eq 'mix') { $mixTrack = $track }
        $estimateText = if ($analysis.Estimated) { ' estimated' } else { '' }
        Add-Check 'Duration' 'INFO' ("'$($entry.reference.file)': {0:N3} s, {1} frames.{2}" -f $seconds, $analysis.Frames, $estimateText) @{ seconds=$seconds; frames=[int64]$analysis.Frames; estimated=[bool]$analysis.Estimated }
        if ($entry.reference.enabled -and $entry.reference.kind -in @('microphone','computer','imported')) {
            if ($analysis.Peak -le 0 -or $peakDb -lt $SilenceThresholdDb) {
                $peakText = if ($null -eq $peakDb) { '-Infinity' } else { '{0:N2}' -f $peakDb }
                Add-Check 'Level' 'FAIL' ("'$($entry.reference.file)' peak {0} dBFS is below {1:N2} dBFS." -f $peakText, $SilenceThresholdDb)
            }
            else {
                $rmsText = if ($null -eq $rmsDb) { '-Infinity' } else { '{0:N2}' -f $rmsDb }
                Add-Check 'Level' 'PASS' ("'$($entry.reference.file)' peak {0:N2} dBFS; RMS {1} dBFS.{2}" -f $peakDb, $rmsText, $estimateText)
            }
        }
    }

    if ($sourceTracks.Count -gt 1) {
        $durations = @($sourceTracks | ForEach-Object { $_.seconds }); $spread = ($durations | Measure-Object -Maximum).Maximum - ($durations | Measure-Object -Minimum).Minimum
        if ($spread -le $ToleranceSeconds) { Add-Check 'Duration' 'PASS' ("Enabled source duration spread is {0:N3} s." -f $spread) @{ spreadSeconds=$spread; toleranceSeconds=$ToleranceSeconds } }
        else { Add-Check 'Duration' 'FAIL' ("Enabled source duration spread {0:N3} s exceeds tolerance {1:N3} s." -f $spread, $ToleranceSeconds) }
    }
    if ($sourceTracks.Count -gt 0 -and $null -ne $mixTrack) {
        $maxSource = (@($sourceTracks | ForEach-Object { $_.seconds }) | Measure-Object -Maximum).Maximum; $difference = [Math]::Abs($mixTrack.seconds - $maxSource)
        if ($difference -le $ToleranceSeconds) { Add-Check 'Duration' 'PASS' ("Mix duration agrees with the longest enabled source within {0:N3} s." -f $difference) }
        else { Add-Check 'Duration' 'FAIL' ("Mix duration differs from the longest enabled source by {0:N3} s." -f $difference) }
    }
    if ($null -ne $mixTrack) {
        $metadataSeconds = [double]$metadata.durationMs / 1000.0; $difference = [Math]::Abs($metadataSeconds - $mixTrack.seconds)
        if ($difference -le $ToleranceSeconds) { Add-Check 'MetadataDuration' 'PASS' ("Metadata duration agrees with mix within {0:N3} s." -f $difference) @{ metadataSeconds=$metadataSeconds; mixSeconds=$mixTrack.seconds } }
        else { Add-Check 'MetadataDuration' 'FAIL' ("Metadata duration differs from mix by {0:N3} s." -f $difference) }
    }
    else { Add-Check 'MetadataDuration' 'FAIL' 'Mix duration could not be measured.' }

    $failed = @($checks | Where-Object { $_.status -eq 'FAIL' }).Count -gt 0
    $result = [pscustomobject]@{
        path=$recordingPath
        overall=$(if ($failed) {'FAIL'} else {'PASS'})
        checks=@($checks | ForEach-Object { $_ })
        tracks=@($tracks | ForEach-Object { $_ })
    }
    if ($Json) { $result | ConvertTo-Json -Depth 8 -Compress }
    else {
        Write-Host "Recording: $recordingPath"
        $checks | Select-Object name,status,message | Format-Table -AutoSize -Wrap
        if ($tracks.Count -gt 0) { $tracks | Select-Object file,seconds,frames,sampleRate,channels,peakDb,rmsDb,estimated | Format-Table -AutoSize }
        Write-Host "Overall: $($result.overall)"
    }
    if ($failed) { exit 1 } else { exit 0 }
}
catch {
    [Console]::Error.WriteLine(($_ | Format-List * -Force | Out-String))
    exit 2
}
