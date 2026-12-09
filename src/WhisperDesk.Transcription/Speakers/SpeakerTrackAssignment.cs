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
    /// <returns>
    /// Each assigned speaker id's voice centroid (empty when the diarizer produces none). Only ids that
    /// at least one segment received are included.
    /// </returns>
    public static async Task<IReadOnlyDictionary<string, SpeakerVoiceCentroid>> DiarizeAndAssignAsync(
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
        var result = await CancellableSpeakerDiarization.RunAsync(
            token => diarizer.DiarizeWithCentroidsAsync(
                wav16kMonoPath,
                expectedSpeakerCount,
                threadCount,
                matchThreshold,
                progress,
                token),
            onAbandoned,
            cancellationToken).ConfigureAwait(false);

        var idsByCluster = new Dictionary<int, string>();
        SpeakerAssigner.Assign(
            segments,
            result.Spans,
            source,
            cluster =>
            {
                var id = clusterToSpeakerId(cluster);
                idsByCluster[cluster] = id;
                return id;
            });

        var centroids = new Dictionary<string, SpeakerVoiceCentroid>(StringComparer.Ordinal);
        foreach (var (cluster, centroid) in result.Centroids)
        {
            if (idsByCluster.TryGetValue(cluster, out var speakerId))
            {
                centroids[speakerId] = centroid;
            }
        }

        return centroids;
    }
}
