namespace WhisperDesk.Transcription.Models;

public sealed record TranscriptionProgress(
    int TrackNumber,
    int TrackCount,
    TranscriptSource Source,
    TimeSpan Processed,
    TimeSpan Total,
    string Message)
{
    public double? Fraction => Total <= TimeSpan.Zero
        ? null
        : Math.Clamp(Processed.TotalMilliseconds / Total.TotalMilliseconds, 0d, 1d);
}
