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

    /// <summary>
    /// Free-form tags for organizing recordings (e.g. "Interview", "Podcast"), normalized via
    /// <see cref="RecordingTags.Normalize(IEnumerable{string?})"/> before being persisted.
    /// Settable (not <c>init</c>) so a tag edit can replace the whole list and be reverted
    /// atomically in memory if the write fails. Serialized as <c>"tags"</c> in <c>recording.json</c>;
    /// absent in files written before this was added, which deserialize to an empty list.
    /// </summary>
    public List<string> Tags { get; set; } = [];

    /// <summary>
    /// Capture-device changes made after the recording started (user switches, automatic reconnects,
    /// disconnects), oldest first. Serialized as <c>"deviceChanges"</c>; absent in files written before
    /// this existed, which deserialize to an empty list. <see cref="Microphone"/> and
    /// <see cref="ComputerAudio"/> still describe the devices the recording started with.
    /// </summary>
    public List<DeviceChangeMetadata> DeviceChanges { get; init; } = [];

    public List<string> Errors { get; init; } = [];
}

public sealed class ImportedAudioMetadata
{
    public required string OriginalFileName { get; init; }

    public string? ManagedFile { get; init; }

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
