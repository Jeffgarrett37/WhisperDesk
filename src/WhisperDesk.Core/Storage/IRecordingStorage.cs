using WhisperDesk.Core.Models;

namespace WhisperDesk.Core.Storage;

public interface IRecordingStorage
{
    AppDataPaths Paths { get; }

    Task<RecordingPaths> CreateSessionAsync(DateTimeOffset createdAt, CancellationToken cancellationToken = default);

    Task SaveMetadataAsync(RecordingPaths paths, RecordingMetadata metadata, CancellationToken cancellationToken = default);

    Task<RecordingMetadata?> TryLoadMetadataAsync(string metadataFile, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordingCatalogItem>> GetHistoryAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns recordings whose metadata <see cref="RecordingMetadata.State"/> is
    /// <see cref="RecordingState.Preparing"/>, <see cref="RecordingState.Recording"/>, or
    /// <see cref="RecordingState.Stopping"/> — i.e. sessions that a clean stop never finalized.
    /// <see cref="RecordingState.Error"/> is deliberately excluded: that state was written by a
    /// handled failure path and already surfaced to the user, so its files are left as diagnostic evidence.
    /// </summary>
    Task<IReadOnlyList<RecordingCatalogItem>> GetInterruptedAsync(CancellationToken cancellationToken = default);

    Task RenameAsync(RecordingCatalogItem recording, string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces <paramref name="recording"/>'s tags with <paramref name="tags"/> after normalizing
    /// them via <see cref="RecordingTags.Normalize(IEnumerable{string?})"/>, and persists the
    /// change. Reverts the in-memory tags if the write fails.
    /// </summary>
    Task SetTagsAsync(RecordingCatalogItem recording, IReadOnlyList<string> tags, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces <paramref name="recording"/>'s markers (label edits, deletes) and persists the change
    /// atomically. Reverts the in-memory list if the write fails.
    /// </summary>
    Task SetMarkersAsync(RecordingCatalogItem recording, IReadOnlyList<RecordingMarker> markers, CancellationToken cancellationToken = default);

    Task DeleteAsync(RecordingCatalogItem recording, CancellationToken cancellationToken = default);
}
