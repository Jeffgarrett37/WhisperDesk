using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Core.Storage;

public sealed class RecordingStorage(AppDataPaths appDataPaths) : IRecordingStorage
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public AppDataPaths Paths => appDataPaths;

    public Task<RecordingPaths> CreateSessionAsync(DateTimeOffset createdAt, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        appDataPaths.EnsureCreated();

        var id = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        var baseName = createdAt.LocalDateTime.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
        var directory = Path.Combine(appDataPaths.RecordingsDirectory, baseName);
        var suffix = 2;
        while (Directory.Exists(directory))
        {
            directory = Path.Combine(appDataPaths.RecordingsDirectory, $"{baseName}_{suffix++}");
        }

        Directory.CreateDirectory(directory);
        return Task.FromResult(new RecordingPaths(id, directory));
    }

    public async Task SaveMetadataAsync(
        RecordingPaths paths,
        RecordingMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(paths.DirectoryPath);
        var temporaryFile = paths.MetadataFile + ".tmp";
        await using (var stream = new FileStream(temporaryFile, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
        {
            await JsonSerializer.SerializeAsync(stream, metadata, JsonOptions, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }

        File.Move(temporaryFile, paths.MetadataFile, overwrite: true);
    }

    public async Task<RecordingMetadata?> TryLoadMetadataAsync(
        string metadataFile,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var stream = File.OpenRead(metadataFile);
            return await JsonSerializer.DeserializeAsync<RecordingMetadata>(stream, JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<RecordingCatalogItem>> GetHistoryAsync(CancellationToken cancellationToken = default)
    {
        appDataPaths.EnsureCreated();
        var results = new List<RecordingCatalogItem>();

        foreach (var directory in Directory.EnumerateDirectories(appDataPaths.RecordingsDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var metadataFile = Path.Combine(directory, "recording.json");
            if (!File.Exists(metadataFile))
            {
                continue;
            }

            var metadata = await TryLoadMetadataAsync(metadataFile, cancellationToken);
            if (metadata is not null && metadata.State == RecordingState.Completed)
            {
                var item = new RecordingCatalogItem(directory, metadata);
                if (File.Exists(item.MixPath))
                {
                    results.Add(item);
                }
            }
        }

        return results.OrderByDescending(item => item.Metadata.CreatedAt).ToArray();
    }

    public async Task<IReadOnlyList<RecordingCatalogItem>> GetInterruptedAsync(CancellationToken cancellationToken = default)
    {
        appDataPaths.EnsureCreated();
        var results = new List<RecordingCatalogItem>();

        foreach (var directory in Directory.EnumerateDirectories(appDataPaths.RecordingsDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var metadataFile = Path.Combine(directory, "recording.json");
            if (!File.Exists(metadataFile))
            {
                continue;
            }

            var metadata = await TryLoadMetadataAsync(metadataFile, cancellationToken);
            if (metadata is not null &&
                metadata.State is RecordingState.Preparing or RecordingState.Recording or RecordingState.Stopping)
            {
                results.Add(new RecordingCatalogItem(directory, metadata));
            }
        }

        return results.OrderBy(item => item.Metadata.CreatedAt).ToArray();
    }

    public async Task RenameAsync(
        RecordingCatalogItem recording,
        string name,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recording);
        var normalized = name.Trim();
        if (normalized.Length == 0)
        {
            throw new ArgumentException("Recording name cannot be empty.", nameof(name));
        }

        var previousName = recording.Metadata.Name;
        recording.Metadata.Name = normalized;
        try
        {
            await SaveMetadataAsync(
                new RecordingPaths(recording.Metadata.Id, recording.DirectoryPath),
                recording.Metadata,
                cancellationToken);
        }
        catch
        {
            // The write failed; revert the in-memory name so the caller's own state (and any
            // equality/comparison against it, such as a "can retry" check) reflects reality.
            recording.Metadata.Name = previousName;
            throw;
        }
    }

    public async Task SetTagsAsync(
        RecordingCatalogItem recording,
        IReadOnlyList<string> tags,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(tags);
        var normalized = RecordingTags.Normalize(tags);

        var previousTags = recording.Metadata.Tags;
        recording.Metadata.Tags = [.. normalized];
        try
        {
            await SaveMetadataAsync(
                new RecordingPaths(recording.Metadata.Id, recording.DirectoryPath),
                recording.Metadata,
                cancellationToken);
        }
        catch
        {
            // The write failed; revert the in-memory tags so the caller's own state (and any
            // equality/comparison against it) reflects reality.
            recording.Metadata.Tags = previousTags;
            throw;
        }
    }

    /// <summary>
    /// Replaces the recording's markers (label edits and deletes) and saves <c>recording.json</c> atomically,
    /// reverting the in-memory list if the write fails. Markers are kept ordered by offset; blank labels
    /// become <c>null</c>.
    /// </summary>
    public async Task SetMarkersAsync(
        RecordingCatalogItem recording,
        IReadOnlyList<RecordingMarker> markers,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(markers);
        var normalized = markers
            .Select(marker => new RecordingMarker(
                Math.Max(0, marker.OffsetMs),
                string.IsNullOrWhiteSpace(marker.Label) ? null : marker.Label.Trim()))
            .OrderBy(marker => marker.OffsetMs)
            .ToList();

        var previous = recording.Metadata.Markers;
        recording.Metadata.Markers = normalized;
        try
        {
            await SaveMetadataAsync(
                new RecordingPaths(recording.Metadata.Id, recording.DirectoryPath),
                recording.Metadata,
                cancellationToken);
        }
        catch
        {
            recording.Metadata.Markers = previous;
            throw;
        }
    }

    public Task DeleteAsync(RecordingCatalogItem recording, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recording);
        cancellationToken.ThrowIfCancellationRequested();
        var recordingsRoot = Path.GetFullPath(appDataPaths.RecordingsDirectory)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(recording.DirectoryPath)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!target.StartsWith(recordingsRoot, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(target, recordingsRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The recording directory is outside WhisperDesk storage.");
        }

        if (Directory.Exists(recording.DirectoryPath))
        {
            Directory.Delete(recording.DirectoryPath, recursive: true);
        }

        return Task.CompletedTask;
    }
}
