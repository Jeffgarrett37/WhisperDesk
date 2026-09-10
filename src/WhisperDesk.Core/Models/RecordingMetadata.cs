namespace WhisperDesk.Core.Models;

public sealed class RecordingMetadata
{
    public required string Id { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public string? Name { get; set; }

    public long DurationMs { get; set; }

    public RecordingState State { get; set; }

    public required MicrophoneMetadata Microphone { get; init; }

    public required ComputerAudioMetadata ComputerAudio { get; init; }

    public string? MixFile { get; set; }

    public bool Recovered { get; set; }

    public ImportedAudioMetadata? ImportedAudio { get; set; }

    public List<string> Errors { get; init; } = [];
}

public sealed class ImportedAudioMetadata
{
    public required string OriginalFileName { get; init; }

    public required string ManagedFile { get; init; }

    public required string Extension { get; init; }
}

public sealed class MicrophoneMetadata
{
    public bool Enabled { get; init; }

    public string? DeviceId { get; init; }

    public string? FriendlyName { get; init; }

    public string? File { get; set; }

    public WaveFormatMetadata? RecordedFormat { get; set; }
}

public sealed class ComputerAudioMetadata
{
    public ComputerAudioMode Mode { get; init; }

    public string? DeviceId { get; init; }

    public string? FriendlyName { get; init; }

    public string? ProcessName { get; init; }

    public int? ProcessId { get; init; }

    public string? ExecutablePath { get; init; }

    public string? File { get; set; }

    public WaveFormatMetadata? RecordedFormat { get; set; }
}

public sealed record WaveFormatMetadata(int SampleRate, int Channels, int BitsPerSample, string Encoding);
