using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// Downloads, verifies, and removes the two speaker-diarization models. Mirrors
/// <see cref="Acceleration.CudaAccelerationPackManager"/>'s streaming/verify/atomic-rename shape:
/// each file streams into a <c>.part</c> path with <see cref="HttpCompletionOption.ResponseHeadersRead"/>,
/// is verified against a pinned SHA-256, and is renamed into place only on success. Both files must
/// be present for <see cref="IsInstalled"/> to be true, and a single <see cref="SemaphoreSlim"/>
/// serializes downloads/deletes the same way <c>WhisperModelManager.modelGates</c> does per model.
/// </summary>
public sealed class SpeakerModelManager(HttpClient httpClient, AppDataPaths paths) : ISpeakerModelManager, IDisposable
{
    /// <summary>
    /// Pinned to the Hugging Face commit sha (not <c>resolve/main</c>) so the URL can never change
    /// under us. Regenerate with <c>curl -sI https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0/resolve/main/model.onnx</c>
    /// and read the <c>X-Repo-Commit</c> response header.
    /// </summary>
    public const string SegmentationUrl =
        "https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0/resolve/9403a6902bb58e3d5ae8c7e77c3422de279db2e0/model.onnx";

    public const string SegmentationFileName = "pyannote-segmentation-3.0.onnx";

    public const long SegmentationSizeBytes = 5_992_913;

    /// <summary>SHA-256 of the 5,992,913-byte pyannote-segmentation-3.0 ONNX model, verified 2026-09-11.</summary>
    public const string SegmentationSha256 = "220ad67ca923bef2fa91f2390c786097bf305bceb5e261d4af67b38e938e1079";

    /// <summary>
    /// The GitHub release tag is genuinely misspelled ("recongition") upstream in sherpa-onnx; this
    /// is not a typo here.
    /// </summary>
    public const string EmbeddingUrl =
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/3dspeaker_speech_eres2net_base_sv_zh-cn_3dspeaker_16k.onnx";

    public const string EmbeddingFileName = "3dspeaker-eres2net-base-16k.onnx";

    public const long EmbeddingSizeBytes = 39_593_761;

    /// <summary>SHA-256 of the 39,593,761-byte 3D-Speaker ERes2Net embedding ONNX model, verified 2026-09-11.</summary>
    public const string EmbeddingSha256 = "1a331345f04805badbb495c775a6ddffcdd1a732567d5ec8b3d5749e3c7a5e4b";

    private readonly SemaphoreSlim gate = new(1, 1);

    public void Dispose() => gate.Dispose();

    public bool IsInstalled => IsFilePresent(RawSegmentationModelPath) && IsFilePresent(RawEmbeddingModelPath);

    public long ApproximateSizeBytes => SegmentationSizeBytes + EmbeddingSizeBytes;

    public string SegmentationModelPath
    {
        get
        {
            var path = RawSegmentationModelPath;
            AssertAnsiCompatiblePath(path);
            return path;
        }
    }

    public string EmbeddingModelPath
    {
        get
        {
            var path = RawEmbeddingModelPath;
            AssertAnsiCompatiblePath(path);
            return path;
        }
    }

    private string SpeakerModelsDirectory => Path.Combine(paths.ModelsDirectory, "speaker");

    private string RawSegmentationModelPath => Path.Combine(SpeakerModelsDirectory, SegmentationFileName);

    private string RawEmbeddingModelPath => Path.Combine(SpeakerModelsDirectory, EmbeddingFileName);

    public async Task DownloadAsync(
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (IsInstalled)
        {
            return;
        }

        Directory.CreateDirectory(SpeakerModelsDirectory);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsInstalled)
            {
                return;
            }

            var combinedTotal = ApproximateSizeBytes;
            await DownloadOneAsync(
                SegmentationUrl,
                RawSegmentationModelPath,
                SegmentationSha256,
                priorBytes: 0,
                combinedTotal,
                progress,
                cancellationToken).ConfigureAwait(false);
            await DownloadOneAsync(
                EmbeddingUrl,
                RawEmbeddingModelPath,
                EmbeddingSha256,
                priorBytes: SegmentationSizeBytes,
                combinedTotal,
                progress,
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            TryDelete(RawSegmentationModelPath + ".part");
            TryDelete(RawEmbeddingModelPath + ".part");
            throw;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            TryDelete(RawSegmentationModelPath);
            TryDelete(RawSegmentationModelPath + ".part");
            TryDelete(RawEmbeddingModelPath);
            TryDelete(RawEmbeddingModelPath + ".part");
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task DownloadOneAsync(
        string url,
        string finalPath,
        string expectedSha256,
        long priorBytes,
        long combinedTotal,
        IProgress<ModelDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var partPath = finalPath + ".part";
        TryDelete(partPath);

        using var response = await httpClient
            .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        await using (var destination = new FileStream(
            partPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            128 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            var buffer = new byte[128 * 1024];
            long received = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                received += read;
                progress?.Report(new ModelDownloadProgress(priorBytes + received, combinedTotal));
            }

            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var actualHash = await ComputeSha256Async(partPath, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(actualHash, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            TryDelete(partPath);
            throw new InvalidOperationException(
                $"The downloaded speaker model '{Path.GetFileName(finalPath)}' failed SHA-256 verification (expected {expectedSha256}, got {actualHash}).");
        }

        File.Move(partPath, finalPath, overwrite: true);
    }

    /// <summary>
    /// sherpa-onnx marshals model paths as ANSI (<c>LPStr</c>) strings. If the models directory
    /// contains characters the system ANSI code page cannot round-trip, the native library will
    /// fail to open the model with an opaque error; fail fast here with a clear message instead.
    /// Round-trips through <see cref="Marshal.StringToHGlobalAnsi"/>/<see cref="Marshal.PtrToStringAnsi(nint)"/>
    /// directly (rather than <see cref="System.Text.Encoding.Default"/>, which on .NET 5+ is always
    /// UTF-8 and would never detect this) since that is the exact conversion LPStr marshalling uses.
    /// </summary>
    private static void AssertAnsiCompatiblePath(string path)
    {
        var ansiPointer = Marshal.StringToHGlobalAnsi(path);
        try
        {
            var roundTripped = Marshal.PtrToStringAnsi(ansiPointer);
            if (!string.Equals(roundTripped, path, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"The speaker model path '{path}' contains characters that cannot be represented in the " +
                    "system ANSI code page. sherpa-onnx marshals model paths as ANSI strings and will fail to " +
                    "load them from this location. Move WhisperDesk's data folder to a path using only ASCII characters.");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(ansiPointer);
        }
    }

    private static bool IsFilePresent(string path)
    {
        var info = new FileInfo(path);
        return info.Exists && info.Length > 0;
    }

    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            128 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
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
}
