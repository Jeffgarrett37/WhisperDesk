namespace WhisperDesk.Transcription.Speakers;

/// <summary>A time span attributed to one diarization cluster, 0-based as produced by sherpa-onnx.</summary>
public sealed record SpeakerSpan(TimeSpan Start, TimeSpan End, int Cluster);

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
}
