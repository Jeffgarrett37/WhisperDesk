using System.Text.Json;
using Microsoft.Extensions.Logging;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// <see cref="IVoiceprintStore"/> backed by one small JSON file. Writes go to a temporary file that is
/// then moved over the real one, so a crash never leaves a half-written file. A file that cannot be
/// parsed is moved aside and treated as empty (the warning names no content). Names, embeddings and
/// audio are never logged.
/// </summary>
public sealed class JsonVoiceprintStore : IVoiceprintStore, IDisposable
{
    private const int CurrentVersion = 1;
    private const int MaxNameLength = 80;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string filePath;
    private readonly ILogger<JsonVoiceprintStore> logger;
    private readonly TimeProvider timeProvider;
    private readonly SemaphoreSlim gate = new(1, 1);

    public JsonVoiceprintStore(AppDataPaths paths, ILogger<JsonVoiceprintStore> logger, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        filePath = paths.VoicesFile;
        this.logger = logger;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    public void Dispose() => gate.Dispose();

    public async Task<IReadOnlyList<Voiceprint>> ListAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var voices = await LoadAsync(cancellationToken).ConfigureAwait(false);
            return voices.OrderBy(voice => voice.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<Voiceprint> RememberAsync(string name, SpeakerVoiceCentroid centroid, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(centroid);
        var cleanName = CleanName(name) ?? throw new ArgumentException("A voice needs a name.", nameof(name));
        var embedding = VoiceMath.Normalize(centroid.Embedding)
            ?? throw new ArgumentException("The voice fingerprint is empty.", nameof(centroid));

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var voices = await LoadAsync(cancellationToken).ConfigureAwait(false);
            var existingIndex = voices.FindIndex(voice => string.Equals(voice.Name, cleanName, StringComparison.OrdinalIgnoreCase));
            Voiceprint saved;
            if (existingIndex >= 0)
            {
                var existing = voices[existingIndex];
                var merged = VoiceMath.Merge(existing.Embedding, existing.SampleSeconds, embedding, centroid.Seconds);
                saved = existing with
                {
                    Embedding = merged.Embedding,
                    SampleSeconds = merged.Seconds,
                    UpdatedAt = timeProvider.GetUtcNow(),
                };
                voices[existingIndex] = saved;
            }
            else
            {
                saved = new Voiceprint(
                    Guid.NewGuid().ToString("N"),
                    cleanName,
                    embedding,
                    Math.Max(centroid.Seconds, 0d),
                    timeProvider.GetUtcNow());
                voices.Add(saved);
            }

            await SaveAsync(voices, cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Voice remembered ({Merged}); {VoiceCount} voice(s) stored", existingIndex >= 0 ? "merged" : "new", voices.Count);
            return saved;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> RenameAsync(string id, string newName, CancellationToken cancellationToken = default)
    {
        var cleanName = CleanName(newName);
        if (cleanName is null)
        {
            return false;
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var voices = await LoadAsync(cancellationToken).ConfigureAwait(false);
            var index = voices.FindIndex(voice => string.Equals(voice.Id, id, StringComparison.Ordinal));
            if (index < 0
                || voices.Any(voice => !string.Equals(voice.Id, id, StringComparison.Ordinal)
                    && string.Equals(voice.Name, cleanName, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            voices[index] = voices[index] with { Name = cleanName, UpdatedAt = timeProvider.GetUtcNow() };
            await SaveAsync(voices, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var voices = await LoadAsync(cancellationToken).ConfigureAwait(false);
            if (voices.RemoveAll(voice => string.Equals(voice.Id, id, StringComparison.Ordinal)) == 0)
            {
                return false;
            }

            await SaveAsync(voices, cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Voice deleted; {VoiceCount} voice(s) stored", voices.Count);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Trimmed and length-capped, or null when blank.</summary>
    private static string? CleanName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > MaxNameLength ? trimmed[..MaxNameLength].TrimEnd() : trimmed;
    }

    private async Task<List<Voiceprint>> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            return [];
        }

        try
        {
            await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 16 * 1024, FileOptions.Asynchronous);
            var document = await JsonSerializer.DeserializeAsync<VoiceFile>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
            if (document?.Voices is null)
            {
                throw new JsonException("The voices file has no voice list.");
            }

            var voices = new List<Voiceprint>();
            foreach (var entry in document.Voices)
            {
                if (entry is null
                    || string.IsNullOrWhiteSpace(entry.Id)
                    || CleanName(entry.Name) is not { } name
                    || entry.Embedding is null
                    || VoiceMath.Normalize(entry.Embedding) is not { } embedding
                    || voices.Any(existing => string.Equals(existing.Id, entry.Id, StringComparison.Ordinal)
                        || string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                voices.Add(new Voiceprint(entry.Id, name, embedding, Math.Max(entry.SampleSeconds, 0d), entry.UpdatedAt));
            }

            return voices;
        }
        catch (JsonException)
        {
            MoveCorruptFileAside();
            return [];
        }
    }

    private void MoveCorruptFileAside()
    {
        try
        {
            var aside = $"{filePath}.corrupt-{timeProvider.GetUtcNow():yyyyMMddHHmmssfff}";
            File.Move(filePath, aside, overwrite: true);
            logger.LogWarning("The voices file could not be read; it was moved aside and the remembered voices start empty");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The voices file could not be read and could not be moved aside; it is treated as empty");
        }
    }

    private async Task SaveAsync(List<Voiceprint> voices, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var document = new VoiceFile
        {
            Version = CurrentVersion,
            Voices = voices.Select(voice => new VoiceEntry
            {
                Id = voice.Id,
                Name = voice.Name,
                Embedding = voice.Embedding,
                SampleSeconds = voice.SampleSeconds,
                UpdatedAt = voice.UpdatedAt,
            }).ToList(),
        };

        var temporaryPath = filePath + ".tmp";
        await using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None, 16 * 1024, FileOptions.Asynchronous))
        {
            await JsonSerializer.SerializeAsync(stream, document, JsonOptions, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        File.Move(temporaryPath, filePath, overwrite: true);
    }

    private sealed class VoiceFile
    {
        public int Version { get; set; } = CurrentVersion;

        public List<VoiceEntry>? Voices { get; set; }
    }

    private sealed class VoiceEntry
    {
        public string? Id { get; set; }

        public string? Name { get; set; }

        public float[]? Embedding { get; set; }

        public double SampleSeconds { get; set; }

        public DateTimeOffset UpdatedAt { get; set; }
    }
}
