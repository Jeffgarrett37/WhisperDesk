using System.Collections.Concurrent;
using Whisper.net.Ggml;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription;

public sealed class WhisperModelManager(AppDataPaths paths) : IModelManager
{
    // Serializes file operations for a given model so a second download of the same model cannot
    // delete the first one's ".part" file, and a delete cannot race an in-flight download's rename.
    private readonly ConcurrentDictionary<TranscriptionModel, SemaphoreSlim> modelGates = new();

    private static readonly ModelDefinition[] Definitions =
    [
        new(TranscriptionModel.TinyEn, GgmlType.TinyEn, QuantizationType.NoQuantization, "Tiny.en", "Fastest / lowest accuracy", "ggml-tiny.en.bin", 77_700_000),
        new(TranscriptionModel.BaseEn, GgmlType.BaseEn, QuantizationType.NoQuantization, "Base.en", "Fast and usable", "ggml-base.en.bin", 147_900_000),
        new(TranscriptionModel.SmallEn, GgmlType.SmallEn, QuantizationType.NoQuantization, "Small.en", "Balanced CPU choice", "ggml-small.en.bin", 487_600_000),
        new(TranscriptionModel.MediumEn, GgmlType.MediumEn, QuantizationType.NoQuantization, "Medium.en", "Higher English accuracy", "ggml-medium.en.bin", 1_530_000_000),
        new(TranscriptionModel.MediumEnQ5_0, GgmlType.MediumEn, QuantizationType.Q5_0, "Medium.en Q5_0", "Smaller English accuracy model", "ggml-medium.en-q5_0.bin", 539_000_000),
        new(TranscriptionModel.LargeV3Turbo, GgmlType.LargeV3Turbo, QuantizationType.NoQuantization, "Large v3 Turbo", "Fast, near-large accuracy", "ggml-large-v3-turbo.bin", 1_620_000_000),
        new(TranscriptionModel.LargeV3TurboQ5_0, GgmlType.LargeV3Turbo, QuantizationType.Q5_0, "Large v3 Turbo Q5_0", "Compact Turbo variant", "ggml-large-v3-turbo-q5_0.bin", 574_000_000),
        new(TranscriptionModel.LargeV3, GgmlType.LargeV3, QuantizationType.NoQuantization, "Large v3", "Highest accuracy", "ggml-large-v3.bin", 3_100_000_000),
        new(TranscriptionModel.LargeV3Q5_0, GgmlType.LargeV3, QuantizationType.Q5_0, "Large v3 Q5_0", "Compact high-accuracy variant", "ggml-large-v3-q5_0.bin", 1_080_000_000),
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
                info.Exists ? info.Length : null,
                definition.ApproximateSizeBytes);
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

    public TranscriptionModel GetRecommendedModel(Acceleration.ComputeBackend backend) =>
        backend is Acceleration.ComputeBackend.Cuda or Acceleration.ComputeBackend.Vulkan
            ? TranscriptionModel.LargeV3Turbo
            : TranscriptionModel.SmallEn;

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

        var gate = modelGates.GetOrAdd(model, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsInstalled(model))
            {
                return;
            }

            File.Delete(partialPath);
            await using var source = await WhisperGgmlDownloader.Default
                .GetGgmlModelAsync(definition.GgmlType, definition.Quantization, cancellationToken)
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
            TryDelete(partialPath);
            throw;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task DeleteAsync(TranscriptionModel model, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var gate = modelGates.GetOrAdd(model, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            File.Delete(GetModelPath(model));
            File.Delete(GetModelPath(model) + ".part");
        }
        finally
        {
            gate.Release();
        }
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

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static ModelDefinition GetDefinition(TranscriptionModel model) =>
        Definitions.FirstOrDefault(definition => definition.Model == model)
        ?? throw new ArgumentOutOfRangeException(nameof(model), model, "Unsupported Whisper model.");

    private sealed record ModelDefinition(
        TranscriptionModel Model,
        GgmlType GgmlType,
        QuantizationType Quantization,
        string DisplayName,
        string Description,
        string FileName,
        long ApproximateSizeBytes);
}
