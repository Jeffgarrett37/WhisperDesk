using WhisperDesk.Core.Models;

namespace WhisperDesk.Core.Storage;

public interface IRecordingStorage
{
    AppDataPaths Paths { get; }

    Task<RecordingPaths> CreateSessionAsync(DateTimeOffset createdAt, CancellationToken cancellationToken = default);

    Task SaveMetadataAsync(RecordingPaths paths, RecordingMetadata metadata, CancellationToken cancellationToken = default);

    Task<RecordingMetadata?> TryLoadMetadataAsync(string metadataFile, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordingCatalogItem>> GetHistoryAsync(CancellationToken cancellationToken = default);

    Task RenameAsync(RecordingCatalogItem recording, string name, CancellationToken cancellationToken = default);

    Task DeleteAsync(RecordingCatalogItem recording, CancellationToken cancellationToken = default);
}
