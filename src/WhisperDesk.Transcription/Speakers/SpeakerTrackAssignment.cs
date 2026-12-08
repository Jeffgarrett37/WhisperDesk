using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// The shared "diarize a preprocessed track and attribute its segments" step, used by the
/// transcription engine and by <see cref="ISpeakerReidentifier"/> so both behave identically.
/// </summary>
public static class SpeakerTrackAssignment
{
    /// <summary>
    /// Diarizes <paramref name="wav16kMonoPath"/> (cancellably: control returns promptly on a cancel even
    /// while a native chunk is in flight, see <see cref="CancellableSpeakerDiarization"/>) and sets
    /// <c>SpeakerId</c> on every segment through <paramref name="clusterToSpeakerId"/>.
    /// </summary>
    public static async Task DiarizeAndAssignAsync(
        IList<TranscriptSegment> segments,
        TranscriptSource source,
        string wav16kMonoPath,
        int expectedSpeakerCount,
        int threadCount,
        double matchThreshold,
        ISpeakerDiarizer diarizer,
        IProgress<double>? progress,
        Action<Exception?> onAbandoned,
        Func<int, string> clusterToSpeakerId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(diarizer);
        var spans = await CancellableSpeakerDiarization.RunAsync(
            token => diarizer.DiarizeAsync(
                wav16kMonoPath,
                expectedSpeakerCount,
                threadCount,
                matchThreshold,
                progress,
                token),
            onAbandoned,
            cancellationToken).ConfigureAwait(false);

        SpeakerAssigner.Assign(segments, spans, source, clusterToSpeakerId);
    }
}
