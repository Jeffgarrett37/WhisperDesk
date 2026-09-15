namespace WhisperDesk.Transcription.Speech;

/// <summary>
/// Runs local, offline voice-activity detection over a single preprocessed audio track, to gate
/// Whisper transcription to speech-only regions. Never invoked during capture.
/// </summary>
public interface ISpeechDetector
{
    /// <param name="preprocessedWavPath">Path to a 16 kHz mono PCM16 WAV file (the same preprocessed file Whisper will transcribe).</param>
    /// <param name="threadCount">Worker thread count for the VAD model.</param>
    /// <returns>Absolute speech spans for the track. An empty list means no speech was detected.</returns>
    Task<IReadOnlyList<SpeechSpan>> DetectAsync(
        string preprocessedWavPath,
        int threadCount,
        CancellationToken cancellationToken = default);
}
