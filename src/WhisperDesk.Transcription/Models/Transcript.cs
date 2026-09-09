namespace WhisperDesk.Transcription.Models;

public sealed class Transcript
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public required string RecordingId { get; init; }

    public required DateTimeOffset GeneratedAt { get; init; }

    public TranscriptionModel Model { get; init; }

    public required string Language { get; init; }

    public long DurationMs { get; init; }

    public TranscriptStatus Status { get; set; } = TranscriptStatus.Complete;

    public bool Edited { get; set; }

    public List<TranscriptSegment> Segments { get; init; } = [];

    public List<string> Errors { get; init; } = [];
}
