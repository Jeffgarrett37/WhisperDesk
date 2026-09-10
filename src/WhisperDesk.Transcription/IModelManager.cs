using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Acceleration;

namespace WhisperDesk.Transcription;

public interface IModelManager
{
    IReadOnlyList<ModelDescriptor> GetModels();

    string GetModelPath(TranscriptionModel model);

    bool IsInstalled(TranscriptionModel model);

    TranscriptionModel GetRecommendedModel(ComputeBackend backend);

    Task DownloadAsync(
        TranscriptionModel model,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(TranscriptionModel model, CancellationToken cancellationToken = default);
}
