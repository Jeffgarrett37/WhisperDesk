using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Update;

public sealed class GitHubUpdateService(
    HttpClient httpClient,
    AppDataPaths paths,
    AppVersionInfo currentVersion) : IUpdateService
{
    private static readonly Uri ReleasesUri = new(
        "https://api.github.com/repos/Jeffgarrett37/WhisperDesk/releases?per_page=100",
        UriKind.Absolute);

    public async Task<UpdateCheckResult> CheckAsync(
        string? token,
        bool includePrereleases,
        CancellationToken cancellationToken = default)
    {
        using var request = CreateRequest(ReleasesUri, token, "application/vnd.github+json");
        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        ThrowIfRequestFailed(response, token);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var releases = new List<UpdateRelease>();
        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.TryGetProperty("draft", out var draft) && draft.GetBoolean())
            {
                continue;
            }

            var tagName = element.TryGetProperty("tag_name", out var tag) ? tag.GetString() : null;
            if (tagName is null || !tagName.StartsWith('v') || !SemanticVersion.TryParse(tagName, out var version))
            {
                continue;
            }

            var prerelease = element.TryGetProperty("prerelease", out var prereleaseElement) && prereleaseElement.GetBoolean();
            if ((!includePrereleases && (prerelease || version.IsPrerelease)) ||
                !TryFindAssets(element, version, out var setupAssetUrl, out var checksumsAssetUrl))
            {
                continue;
            }

            releases.Add(new UpdateRelease(tagName, version, prerelease, setupAssetUrl, checksumsAssetUrl));
        }

        var newest = releases
            .Where(release => release.Version > currentVersion.Version)
            .OrderByDescending(release => release.Version)
            .FirstOrDefault();
        return newest is null
            ? new UpdateCheckResult(null, $"WhisperDesk {currentVersion.Version} is up to date.")
            : new UpdateCheckResult(newest, $"WhisperDesk {newest.DisplayVersion} is available.");
    }

    public async Task<UpdateInstaller> DownloadAsync(
        UpdateRelease release,
        string? token,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        EnsureGitHubAssetUri(release.SetupAssetApiUrl);
        EnsureGitHubAssetUri(release.ChecksumsAssetApiUrl);

        var setupFileName = $"WhisperDesk-Setup-{release.Version}.exe";
        var manifest = await DownloadTextAssetAsync(release.ChecksumsAssetApiUrl, token, cancellationToken);
        var expectedHash = FindExpectedHash(manifest, setupFileName);
        var targetDirectory = Path.Combine(paths.UpdatesDirectory, release.Version.ToString());
        var finalPath = Path.Combine(targetDirectory, "Setup.exe");
        var partialPath = finalPath + ".part";
        Directory.CreateDirectory(targetDirectory);

        try
        {
            File.Delete(partialPath);
            using var request = CreateRequest(release.SetupAssetApiUrl, token, "application/octet-stream");
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            ThrowIfRequestFailed(response, token);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength;
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var destination = new FileStream(
                partialPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[81920];
                long received = 0;
                while (true)
                {
                    var read = await source.ReadAsync(buffer, cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    received += read;
                    progress?.Report(new ModelDownloadProgress(received, totalBytes));
                }

                await destination.FlushAsync(cancellationToken);
            }

            var actualHash = await ComputeSha256Async(partialPath, cancellationToken);
            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(partialPath);
                File.Delete(finalPath);
                throw new InvalidDataException("The downloaded installer failed SHA-256 verification and was deleted.");
            }

            File.Delete(finalPath);
            File.Move(partialPath, finalPath);
            return new UpdateInstaller(finalPath, expectedHash);
        }
        catch
        {
            File.Delete(partialPath);
            throw;
        }
    }

    public void LaunchInstaller(UpdateInstaller installer)
    {
        ArgumentNullException.ThrowIfNull(installer);
        var actualHash = ComputeSha256(installer.Path);
        if (!string.Equals(actualHash, installer.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(installer.Path);
            throw new InvalidDataException("The staged installer no longer matches its SHA-256 checksum and was deleted.");
        }

        var process = Process.Start(new ProcessStartInfo
        {
            FileName = installer.Path,
            Arguments = "/SILENT /NORESTART",
            UseShellExecute = true,
        });
        if (process is null)
        {
            throw new InvalidOperationException("Windows could not start the WhisperDesk installer.");
        }
    }

    private async Task<string> DownloadTextAssetAsync(Uri uri, string? token, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(uri, token, "application/octet-stream");
        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        ThrowIfRequestFailed(response, token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    private static HttpRequestMessage CreateRequest(Uri uri, string? token, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        // The repository is public, so no credential is needed. A saved token is still sent (and only
        // then), which keeps updates working if the repository is ever made private again and lifts
        // the anonymous hourly rate limit.
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        }

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        request.Headers.UserAgent.ParseAdd("WhisperDesk");
        return request;
    }

    private static void ThrowIfRequestFailed(HttpResponseMessage response, string? token)
    {
        var statusCode = response.StatusCode;
        if (statusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.TooManyRequests))
        {
            return;
        }

        var usedToken = !string.IsNullOrWhiteSpace(token);
        if (IsRateLimited(response))
        {
            throw new UpdateRateLimitException(
                "GitHub's hourly limit for update checks was reached. Wait a while and try again."
                + (usedToken ? string.Empty : " Saving an optional GitHub token raises the limit."));
        }

        if (statusCode == HttpStatusCode.TooManyRequests)
        {
            throw new UpdateRateLimitException("GitHub is limiting update requests right now. Wait a while and try again.");
        }

        if (statusCode == HttpStatusCode.NotFound)
        {
            throw new UpdateAuthenticationException(usedToken
                ? "GitHub could not find the WhisperDesk releases with the saved token. Clear the token in Settings to check without one."
                : "GitHub could not find the WhisperDesk releases. Try again later.");
        }

        throw new UpdateAuthenticationException(usedToken
            ? "GitHub rejected the saved update token. Replace it, or clear it in Settings to check without one."
            : "GitHub refused the update request. Try again later.");
    }

    private static bool IsRateLimited(HttpResponseMessage response)
    {
        if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests))
        {
            return false;
        }

        if (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) &&
            remaining.Any(value => value.Trim() == "0"))
        {
            return true;
        }

        return response.Headers.RetryAfter is not null;
    }

    private static bool TryFindAssets(
        JsonElement release,
        SemanticVersion version,
        out Uri setupAssetUrl,
        out Uri checksumsAssetUrl)
    {
        setupAssetUrl = null!;
        checksumsAssetUrl = null!;
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var expectedSetupName = $"WhisperDesk-Setup-{version}.exe";
        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var nameElement) ? nameElement.GetString() : null;
            var url = asset.TryGetProperty("url", out var urlElement) ? urlElement.GetString() : null;
            if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var parsedUrl))
            {
                continue;
            }

            if (string.Equals(name, expectedSetupName, StringComparison.OrdinalIgnoreCase))
            {
                setupAssetUrl = parsedUrl;
            }
            else if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
            {
                checksumsAssetUrl = parsedUrl;
            }
        }

        return setupAssetUrl is not null && checksumsAssetUrl is not null;
    }

    private static string FindExpectedHash(string manifest, string setupFileName)
    {
        foreach (var line in manifest.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 &&
                parts[0].Length == 64 &&
                parts[0].All(Uri.IsHexDigit) &&
                string.Equals(parts[^1].TrimStart('*'), setupFileName, StringComparison.OrdinalIgnoreCase))
            {
                return parts[0].ToLowerInvariant();
            }
        }

        throw new InvalidDataException($"SHA256SUMS.txt does not contain a checksum for {setupFileName}.");
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexStringLower(hash);
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static void EnsureGitHubAssetUri(Uri uri)
    {
        if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The release contains an invalid GitHub asset URL.");
        }
    }
}
