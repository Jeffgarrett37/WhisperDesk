using Whisper.net.Ggml;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription;

public sealed class WhisperModelManager(AppDataPaths paths) : IModelManager
{
    private static readonly ModelDefinition[] Definitions =
    [
        new(TranscriptionModel.TinyEn, GgmlType.TinyEn, "Tiny.en", "Fastest / lowest accuracy", "ggml-tiny.en.bin"),
        new(TranscriptionModel.BaseEn, GgmlType.BaseEn, "Base.en", "Fast", "ggml-base.en.bin"),
        new(TranscriptionModel.SmallEn, GgmlType.SmallEn, "Small.en", "Recommended", "ggml-small.en.bin"),
        new(TranscriptionModel.MediumEn, GgmlType.MediumEn, "Medium.en", "Higher accuracy", "ggml-medium.en.bin"),
        new(TranscriptionModel.LargeV3, GgmlType.LargeV3, "Large v3", "Highest accuracy", "ggml-large-v3.bin"),
    ];

    public IReadOnlyList<ModelDescriptor> GetModels() => Definitions
        .Select(definition =>
        {
            var file = Path.Combine(paths.ModelsDirectory, definition.FileName);
            var info = new FileInfo(file);
            return new ModelDescriptor(
                definition.Model,
                definition.DisplayName,
                definition.Description,
                definition.FileName,
                info.Exists && info.Length > 0,
                info.Exists ? info.Length : null);
        })
        .ToArray();

    public string GetModelPath(TranscriptionModel model)
    {
        var definition = GetDefinition(model);
        return Path.Combine(paths.ModelsDirectory, definition.FileName);
    }

    public bool IsInstalled(TranscriptionModel model)
    {
        var file = new FileInfo(GetModelPath(model));
        return file.Exists && file.Length > 0;
    }

    public async Task DownloadAsync(
        TranscriptionModel model,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        paths.EnsureCreated();
        var definition = GetDefinition(model);
        var finalPath = GetModelPath(model);
        var partialPath = finalPath + ".part";

        if (IsInstalled(model))
        {
            return;
        }

        File.Delete(partialPath);
        try
        {
            await using var source = await WhisperGgmlDownloader.Default
                .GetGgmlModelAsync(definition.GgmlType, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            var total = TryGetLength(source);
            await using var destination = new FileStream(
                partialPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                128 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var buffer = new byte[128 * 1024];
            long received = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                received += read;
                progress?.Report(new ModelDownloadProgress(received, total));
            }

            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            destination.Close();
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(partialPath, finalPath, overwrite: false);
        }
        catch
        {
            File.Delete(partialPath);
            throw;
        }
    }

    public Task DeleteAsync(TranscriptionModel model, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        File.Delete(GetModelPath(model));
        File.Delete(GetModelPath(model) + ".part");
        return Task.CompletedTask;
    }

    private static long? TryGetLength(Stream stream)
    {
        try
        {
            return stream.CanSeek ? stream.Length : null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static ModelDefinition GetDefinition(TranscriptionModel model) =>
        Definitions.FirstOrDefault(definition => definition.Model == model)
        ?? throw new ArgumentOutOfRangeException(nameof(model), model, "Unsupported Whisper model.");

    private sealed record ModelDefinition(
        TranscriptionModel Model,
        GgmlType GgmlType,
        string DisplayName,
        string Description,
        string FileName);
}
