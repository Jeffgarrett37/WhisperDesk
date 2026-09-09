namespace WhisperDesk.Transcription.Models;

public sealed class TranscriptSegment
{
    public required string Id { get; init; }

    public TranscriptSource Source { get; init; }

    public TimeSpan Start { get; init; }

    public TimeSpan End { get; init; }

    public required string OriginalText { get; init; }

    public required string Text { get; set; }
}
