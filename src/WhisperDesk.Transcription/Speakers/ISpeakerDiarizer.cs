using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>A time span attributed to one diarization cluster, 0-based as produced by sherpa-onnx.</summary>
public sealed record SpeakerSpan(TimeSpan Start, TimeSpan End, int Cluster);

/// <summary>
/// Diarization spans plus one voice fingerprint per cluster (cluster index to centroid), so a cluster's
/// speaker can later be remembered or matched to a remembered voice. A diarizer that cannot produce
/// fingerprints returns an empty dictionary.
/// </summary>
public sealed record SpeakerDiarizationResult(
    IReadOnlyList<SpeakerSpan> Spans,
    IReadOnlyDictionary<int, SpeakerVoiceCentroid> Centroids);

/// <summary>
/// Runs local, offline speaker diarization over a single preprocessed audio track. Never invoked
/// during capture; the engine calls this only after Whisper transcription for the track completes.
/// </summary>
public interface ISpeakerDiarizer
{
    /// <param name="wav16kMonoPath">Path to a 16 kHz mono PCM16 WAV file (the same preprocessed file Whisper transcribed).</param>
    /// <param name="expectedSpeakerCount">0 for automatic clustering; otherwise a fixed speaker count.</param>
    /// <param name="threadCount">
    /// Resolved worker count: chunks are diarized in parallel across up to this many concurrent
    /// workers (each owning its own native model instances), clamped to the number of chunks.
    /// </param>
    /// <param name="matchThreshold">
    /// Auto-mode global re-clustering distance threshold (1 - cosine similarity; lower merges more
    /// aggressively into fewer speakers). Ignored when <paramref name="expectedSpeakerCount"/> is positive.
    /// </param>
    Task<IReadOnlyList<SpeakerSpan>> DiarizeAsync(
        string wav16kMonoPath,
        int expectedSpeakerCount,
        int threadCount,
        double matchThreshold,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// As <see cref="DiarizeAsync"/>, but also returns each cluster's voice centroid (the unit-length,
    /// speech-seconds-weighted mean of its embeddings). The default implementation has no fingerprints.
    /// </summary>
    async Task<SpeakerDiarizationResult> DiarizeWithCentroidsAsync(
        string wav16kMonoPath,
        int expectedSpeakerCount,
        int threadCount,
        double matchThreshold,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var spans = await DiarizeAsync(wav16kMonoPath, expectedSpeakerCount, threadCount, matchThreshold, progress, cancellationToken).ConfigureAwait(false);
        return new SpeakerDiarizationResult(spans, new Dictionary<int, SpeakerVoiceCentroid>());
    }
}
