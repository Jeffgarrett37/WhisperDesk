namespace WhisperDesk.Transcription.Speech;

/// <summary>Tunable thresholds for <see cref="SpeechRegions.Build"/>. See docs/transcription.md for rationale.</summary>
public sealed record SpeechRegionOptions(
    TimeSpan Padding,
    TimeSpan MergeGap,
    TimeSpan MinRegionDuration,
    TimeSpan MaxRegionDuration,
    TimeSpan TargetRegionDuration,
    TimeSpan MaxBridgedSilence)
{
    public static SpeechRegionOptions Default { get; } = new(
        Padding: TimeSpan.FromSeconds(0.4),
        MergeGap: TimeSpan.FromSeconds(1.0),
        MinRegionDuration: TimeSpan.FromSeconds(0.5),
        MaxRegionDuration: TimeSpan.FromSeconds(60),
        TargetRegionDuration: TimeSpan.FromSeconds(28),
        MaxBridgedSilence: TimeSpan.FromSeconds(10));
}
