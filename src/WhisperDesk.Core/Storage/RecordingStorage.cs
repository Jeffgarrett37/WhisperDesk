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
}
