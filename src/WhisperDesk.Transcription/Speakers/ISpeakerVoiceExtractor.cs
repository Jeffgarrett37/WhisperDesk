using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>A span of one speaker's speech within a track.</summary>
public readonly record struct VoiceTimeRange(TimeSpan Start, TimeSpan End)
{
    public TimeSpan Duration => End > Start ? End - Start : TimeSpan.Zero;
}

/// <summary>
/// Computes a voice fingerprint for the given time ranges of a preprocessed track, using the same local
/// sherpa-onnx embedding model as speaker identification. Used by "Remember this voice" when a
/// transcript no longer has its in-memory centroids (for example after a restart). Never run during capture.
/// </summary>
public interface ISpeakerVoiceExtractor
{
    /// <param name="wav16kMonoPath">A 16 kHz mono PCM16 WAV (the output of the audio preprocessor).</param>
    /// <returns>The centroid, or null when the ranges hold too little speech to fingerprint.</returns>
    Task<SpeakerVoiceCentroid?> ExtractAsync(
        string wav16kMonoPath,
        IReadOnlyList<VoiceTimeRange> ranges,
        CancellationToken cancellationToken = default);
}
