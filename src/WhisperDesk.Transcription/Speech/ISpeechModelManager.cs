using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speech;

/// <summary>
/// Manages the optional Silero VAD model, used to gate Whisper transcription to speech-only
/// regions, under <c>%LOCALAPPDATA%\WhisperDesk\Models\vad</c>.
/// </summary>
public interface ISpeechModelManager
{
    /// <summary>True when the model file is present on disk.</summary>
    bool IsInstalled { get; }

    /// <summary>The download size of the model, in bytes.</summary>
    long ApproximateSizeBytes { get; }

    /// <summary>Full path to the Silero VAD ggml model.</summary>
    string ModelPath { get; }

    Task DownloadAsync(IProgress<ModelDownloadProgress>? progress = null, CancellationToken cancellationToken = default);

    Task DeleteAsync(CancellationToken cancellationToken = default);
}
