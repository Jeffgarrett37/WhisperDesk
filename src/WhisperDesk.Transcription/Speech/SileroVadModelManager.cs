using System.Security.Cryptography;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speech;

/// <summary>
/// Downloads, verifies, and removes the Silero VAD model used to gate Whisper transcription to
/// speech-only regions. Mirrors <see cref="Speakers.SpeakerModelManager"/>'s streaming/verify/atomic-rename
/// shape: the file streams into a <c>.part</c> path with <see cref="HttpCompletionOption.ResponseHeadersRead"/>,
/// is verified against a pinned SHA-256, and is renamed into place only on success. A single
/// <see cref="SemaphoreSlim"/> serializes downloads/deletes, the same way <c>SpeakerModelManager.gate</c> does.
/// </summary>
public sealed class SileroVadModelManager(HttpClient httpClient, AppDataPaths paths) : ISpeechModelManager, IDisposable
{
    /// <summary>
    /// Pinned to the Hugging Face commit sha (not <c>resolve/main</c>) so the URL can never change
    /// under us. Regenerate with <c>curl -sI https://huggingface.co/ggml-org/whisper-vad/resolve/main/ggml-silero-v5.1.2.bin</c>
    /// and read the <c>X-Repo-Commit</c> response header.
    /// </summary>
    public const string ModelUrl =
        "https://huggingface.co/ggml-org/whisper-vad/resolve/9ffd54a1e1ee413ddf265af9913beaf518d1639b/ggml-silero-v5.1.2.bin";

    public const string ModelFileName = "ggml-silero-v5.1.2.bin";

    public const long ModelSizeBytes = 885_098;

    /// <summary>SHA-256 of the 885,098-byte Silero VAD ggml model, verified 2026-09-15.</summary>
    public const string ModelSha256 = "29940d98d42b91fbd05ce489f3ecf7c72f0a42f027e4875919a28fb4c04ea2cf";

    private readonly SemaphoreSlim gate = new(1, 1);

    public void Dispose() => gate.Dispose();

    public bool IsInstalled => IsFilePresent(RawModelPath);

    public long ApproximateSizeBytes => ModelSizeBytes;

    public string ModelPath => RawModelPath;

    private string VadModelsDirectory => Path.Combine(paths.ModelsDirectory, "vad");

    private string RawModelPath => Path.Combine(VadModelsDirectory, ModelFileName);

    public async Task DownloadAsync(
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (IsInstalled)
        {
            return;
        }

        Directory.CreateDirectory(VadModelsDirectory);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsInstalled)
            {
                return;
            }

            await DownloadOneAsync(ModelUrl, RawModelPath, ModelSha256, ModelSizeBytes, progress, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            TryDelete(RawModelPath + ".part");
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
            TryDelete(RawModelPath);
            TryDelete(RawModelPath + ".part");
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
        long totalBytes,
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
                progress?.Report(new ModelDownloadProgress(received, totalBytes));
            }

            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var actualHash = await ComputeSha256Async(partPath, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(actualHash, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            TryDelete(partPath);
            throw new InvalidOperationException(
                $"The downloaded speech detection model '{Path.GetFileName(finalPath)}' failed SHA-256 verification (expected {expectedSha256}, got {actualHash}).");
        }

        File.Move(partPath, finalPath, overwrite: true);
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
