namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// The single rule for whether a speaker holds enough of a track's speech to count as a real,
/// told-apart speaker. Used for the "requested N but only M speakers" warnings (the diarizer's log
/// and the transcription status message) so they cannot disagree. It does not drive the clustering.
/// </summary>
public static class SpeakerSubstance
{
    /// <summary>A speaker must hold at least this share of the track's total speech.</summary>
    public const double MinSpeakerShare = 0.05;

    /// <summary>Lower bound on the clustering's minimum-weight floor, however short the track is.</summary>
    public const double MinSpeakerSecondsFloor = 1d;

    /// <summary>Upper bound on the clustering's minimum-weight floor, however long the track is.</summary>
    public const double MinSpeakerSecondsCap = 15d;

    /// <summary>
    /// The clusterer's absolute minimum weight (5 % of the speech, clamped to 1-15 s), which keeps a
    /// stray sliver from becoming a speaker. Unchanged by the share rule below.
    /// </summary>
    public static double MinClusterWeight(double totalSpeechSeconds) =>
        Math.Clamp(MinSpeakerShare * totalSpeechSeconds, MinSpeakerSecondsFloor, MinSpeakerSecondsCap);

    /// <summary>
    /// True when <paramref name="speakerSeconds"/> clears both the absolute floor and at least
    /// <see cref="MinSpeakerShare"/> of <paramref name="totalSpeechSeconds"/>. The share test is what
    /// makes a 19 s speaker in a 30 minute recording not count, even though 19 s clears the 15 s cap.
    /// </summary>
    public static bool IsSubstantive(double speakerSeconds, double totalSpeechSeconds) =>
        speakerSeconds >= MinClusterWeight(totalSpeechSeconds) &&
        speakerSeconds >= MinSpeakerShare * totalSpeechSeconds;

    public static int CountSubstantive(IReadOnlyCollection<double> speakerSeconds)
    {
        ArgumentNullException.ThrowIfNull(speakerSeconds);
        var total = speakerSeconds.Sum();
        return speakerSeconds.Count(seconds => IsSubstantive(seconds, total));
    }
}
