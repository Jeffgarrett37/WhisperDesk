using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// The shortcut for a request for exactly one speaker: with one speaker there is nothing to tell
/// apart, so the expensive sherpa-onnx diarization is skipped and every segment goes to cluster 0 —
/// the same cluster id (and so the same mapped speaker id) a real one-speaker diarization produces.
/// </summary>
public static class SingleSpeakerAssignment
{
    /// <summary>True when the request asks for exactly one speaker, so diarization can be skipped.</summary>
    public static bool Applies(int expectedSpeakerCount) => expectedSpeakerCount == 1;

    /// <summary>
    /// Assigns every segment to the first cluster through <paramref name="clusterToSpeakerId"/>,
    /// without calling any diarizer.
    /// </summary>
    public static void Assign(
        IList<TranscriptSegment> segments,
        TranscriptSource source,
        Func<int, string> clusterToSpeakerId)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(clusterToSpeakerId);

        if (segments.Count == 0)
        {
            return;
        }

        var end = segments.Max(segment => segment.End);
        SpeakerAssigner.Assign(
            segments,
            [new SpeakerSpan(TimeSpan.Zero, end > TimeSpan.Zero ? end : TimeSpan.FromTicks(1), 0)],
            source,
            clusterToSpeakerId);
    }
}
