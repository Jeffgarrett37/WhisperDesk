using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// Manages the two sherpa-onnx speaker-diarization models (pyannote segmentation and the
/// 3D-Speaker embedding model) under <c>%LOCALAPPDATA%\WhisperDesk\Models\speaker</c>.
/// </summary>
public interface ISpeakerModelManager
{
    /// <summary>True only when both models are present on disk.</summary>
    bool IsInstalled { get; }

    /// <summary>The combined download size of both models, in bytes.</summary>
    long ApproximateSizeBytes { get; }

    /// <summary>
    /// Full path to the pyannote segmentation model. Throws <see cref="InvalidOperationException"/>
    /// if the models directory contains characters the system ANSI code page cannot represent,
    /// since sherpa-onnx marshals model paths as ANSI strings.
    /// </summary>
    string SegmentationModelPath { get; }

    /// <summary>Full path to the 3D-Speaker embedding model. Same ANSI-path guard as <see cref="SegmentationModelPath"/>.</summary>
    string EmbeddingModelPath { get; }

    Task DownloadAsync(IProgress<ModelDownloadProgress>? progress = null, CancellationToken cancellationToken = default);

    Task DeleteAsync(CancellationToken cancellationToken = default);
}
