using System.IO.Compression;
using System.Security.Cryptography;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Acceleration;

/// <summary>
/// Downloads and installs the optional CUDA 13 native runtime pack from nuget.org into
/// <c>%LOCALAPPDATA%\WhisperDesk\Runtimes\runtimes\cuda\win-x64</c>. The download is verified
/// against a pinned SHA-256 of the exact <c>whisper.net.runtime.cuda.windows</c> nupkg, only the
/// five <c>build/win-x64/*.dll</c> natives are extracted, and every entry is checked for
/// path traversal and against the name allowlist before anything is written into place.
/// </summary>
public sealed class CudaAccelerationPackManager(HttpClient httpClient, AppDataPaths paths) : IAccelerationPackManager
{
    /// <summary>
    /// The nupkg version to fetch. Kept equal to the <c>Whisper.net</c> managed package version
    /// (asserted by a test) so the native ABI always matches the loader.
    /// </summary>
    public const string PinnedPackVersion = "1.9.1";

    /// <summary>
    /// SHA-256 of
    /// <c>https://api.nuget.org/v3-flatcontainer/whisper.net.runtime.cuda.windows/1.9.1/whisper.net.runtime.cuda.windows.1.9.1.nupkg</c>
    /// (142,586,522 bytes). Regenerate with the command documented in <c>docs/acceleration.md</c>.
    /// </summary>
    public const string PinnedPackSha256 = "3b765c9690c114825af1e9fd48e8f2e6f8b798c314d29e27e09640da479dfceb";

    private const string PackageId = "whisper.net.runtime.cuda.windows";
    private const string AllowedEntryPrefix = "build/win-x64/";

    /// <summary>The native files the CUDA backend needs, and the only entries ever extracted.</summary>
    public static readonly IReadOnlyList<string> NativeFileNames =
    [
        "whisper.dll",
        "ggml-whisper.dll",
        "ggml-base-whisper.dll",
        "ggml-cpu-whisper.dll",
        "ggml-cuda-whisper.dll",
    ];

    public string PackVersion => PinnedPackVersion;

    public bool IsInstalled => IsInstalledAt(GetInstallDirectory(paths));

    /// <summary>The directory the CUDA natives are installed into, and probed from by the loader.</summary>
    public static string GetInstallDirectory(AppDataPaths paths) =>
        Path.Combine(paths.RuntimesDirectory, "runtimes", "cuda", "win-x64");

    private static bool IsInstalledAt(string directory) =>
        NativeFileNames.All(name => File.Exists(Path.Combine(directory, name)));

    public async Task DownloadAsync(
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var installDirectory = GetInstallDirectory(paths);
        if (IsInstalledAt(installDirectory))
        {
            return;
        }

        Directory.CreateDirectory(paths.RuntimesDirectory);
        var nupkgPartPath = Path.Combine(paths.RuntimesDirectory, "cuda.nupkg.part");
        var stagingDirectory = installDirectory + ".part";

        try
        {
            TryDelete(nupkgPartPath);
            TryDeleteDirectory(stagingDirectory);

            var url = $"https://api.nuget.org/v3-flatcontainer/{PackageId}/{PinnedPackVersion}/{PackageId}.{PinnedPackVersion}.nupkg";
            using var response = await httpClient
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;

            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var destination = new FileStream(
                nupkgPartPath,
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
                    progress?.Report(new ModelDownloadProgress(received, total));
                }

                await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();

            var actualHash = await ComputeSha256Async(nupkgPartPath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(actualHash, PinnedPackSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"The downloaded CUDA pack failed SHA-256 verification (expected {PinnedPackSha256}, got {actualHash}).");
            }

            Directory.CreateDirectory(stagingDirectory);
            await using (var archiveStream = new FileStream(
                nupkgPartPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read))
            {
                ExtractAllowlistedNatives(archiveStream, stagingDirectory);
            }

            if (!IsInstalledAt(stagingDirectory))
            {
                throw new InvalidOperationException("The CUDA pack archive did not contain every required native file.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(installDirectory)!);
            TryDeleteDirectory(installDirectory);
            Directory.Move(stagingDirectory, installDirectory);
            TryDelete(nupkgPartPath);
        }
        catch
        {
            TryDelete(nupkgPartPath);
            TryDeleteDirectory(stagingDirectory);
            throw;
        }
    }

    public Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var installDirectory = GetInstallDirectory(paths);
        TryDeleteDirectory(installDirectory);
        TryDeleteDirectory(installDirectory + ".part");
        TryDelete(Path.Combine(paths.RuntimesDirectory, "cuda.nupkg.part"));

        // Prune now-empty scaffolding so a stale Runtimes tree cannot look "present" to the loader.
        var cudaParent = Path.GetDirectoryName(installDirectory);
        var runtimesParent = cudaParent is null ? null : Path.GetDirectoryName(cudaParent);
        TryDeleteDirectoryIfEmpty(cudaParent);
        TryDeleteDirectoryIfEmpty(runtimesParent);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Extracts only <c>build/win-x64/{allowlisted}.dll</c> entries from a nupkg (zip) stream into
    /// <paramref name="targetDirectory"/>. Throws on any zip-slip path, any <c>build/win-x64/</c>
    /// entry that is not an allowlisted DLL, and any duplicate. Other archive entries are ignored.
    /// </summary>
    public static void ExtractAllowlistedNatives(Stream archiveStream, string targetDirectory)
    {
        var targetRoot = Path.GetFullPath(targetDirectory);
        var separator = Path.DirectorySeparatorChar;
        using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: true);
        var extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in archive.Entries)
        {
            var normalized = entry.FullName.Replace('\\', '/');
            if (!normalized.StartsWith(AllowedEntryPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (normalized.EndsWith('/'))
            {
                continue;
            }

            var name = normalized[AllowedEntryPrefix.Length..];
            if (name.Contains('/') || !NativeFileNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"The CUDA pack archive contains a non-allowlisted entry: '{entry.FullName}'.");
            }

            var destinationPath = Path.GetFullPath(Path.Combine(targetRoot, name));
            if (!destinationPath.StartsWith(targetRoot + separator, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"The CUDA pack archive contains an entry that escapes the target directory: '{entry.FullName}'.");
            }

            if (!extracted.Add(name))
            {
                throw new InvalidOperationException($"The CUDA pack archive contains a duplicate entry: '{entry.FullName}'.");
            }

            entry.ExtractToFile(destinationPath, overwrite: true);
        }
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

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteDirectoryIfEmpty(string? path)
    {
        try
        {
            if (path is not null && Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
