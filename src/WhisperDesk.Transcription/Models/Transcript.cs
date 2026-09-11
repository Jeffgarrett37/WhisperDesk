namespace WhisperDesk.Transcription.Models;

public sealed class Transcript
{
    public const int CurrentSchemaVersion = 2;

    /// <summary>
    /// Settable (not <c>init</c>) so <see cref="TranscriptRepository"/> can upgrade a loaded
    /// version-1 transcript to <see cref="CurrentSchemaVersion"/> the next time it is saved,
    /// without rewriting the file merely because it was opened.
    /// </summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public required string RecordingId { get; init; }

    public required DateTimeOffset GeneratedAt { get; init; }

    public TranscriptionModel Model { get; init; }

    public required string Language { get; init; }

    public long DurationMs { get; init; }

    public TranscriptStatus Status { get; set; } = TranscriptStatus.Complete;

    public bool Edited { get; set; }

    public List<TranscriptSegment> Segments { get; init; } = [];

    /// <summary>Every speaker referenced by <see cref="Segments"/>' <c>SpeakerId</c>, kept consistent by <see cref="TranscriptSpeakers.EnsureConsistent"/>.</summary>
    public List<TranscriptSpeaker> Speakers { get; init; } = [];

    public List<string> Errors { get; init; } = [];
}
