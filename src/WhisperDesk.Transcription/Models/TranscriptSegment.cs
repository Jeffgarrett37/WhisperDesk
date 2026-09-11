namespace WhisperDesk.Transcription.Models;

public sealed class TranscriptSegment
{
    public required string Id { get; init; }

    public TranscriptSource Source { get; init; }

    public TimeSpan Start { get; init; }

    public TimeSpan End { get; init; }

    public required string OriginalText { get; init; }

    public required string Text { get; set; }

    /// <summary>
    /// The id of the <see cref="TranscriptSpeaker"/> this segment is attributed to. Null for
    /// legacy (schema version 1) transcripts and for segments a diarizer could not confidently
    /// assign; <see cref="TranscriptSpeakers.EnsureConsistent"/> repairs null or dangling values
    /// to a source-appropriate default. User-settable so a segment can be reassigned in the UI.
    /// </summary>
    public string? SpeakerId { get; set; }
}
