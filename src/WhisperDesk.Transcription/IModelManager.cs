using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription;

public interface IModelManager
{
    IReadOnlyList<ModelDescriptor> GetModels();

    string GetModelPath(TranscriptionModel model);

    bool IsInstalled(TranscriptionModel model);

    Task DownloadAsync(
        TranscriptionModel model,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(TranscriptionModel model, CancellationToken cancellationToken = default);
}
