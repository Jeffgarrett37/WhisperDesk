namespace WhisperDesk.Transcription.Models;

/// <summary>
/// A named speaker within a transcript. Ids are stable and human-readable (never GUIDs):
/// <c>you</c> for the microphone track; <c>computer-1</c>, <c>computer-2</c>, ... and
/// <c>imported-1</c>, <c>imported-2</c>, ... for diarized clusters, numbered by order of first
/// appearance in time; <c>manual-1</c>, ... for speakers added by hand in the UI.
/// </summary>
public sealed class TranscriptSpeaker
{
    public required string Id { get; init; }

    public required string Name { get; set; }

    public TranscriptSource Source { get; init; }
}
