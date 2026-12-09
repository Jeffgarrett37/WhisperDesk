using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Update;

public interface IUpdateService
{
    Task<UpdateCheckResult> CheckAsync(
        string? token,
        bool includePrereleases,
        CancellationToken cancellationToken = default);

    Task<UpdateInstaller> DownloadAsync(
        UpdateRelease release,
        string? token,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    void LaunchInstaller(UpdateInstaller installer);
}

public sealed record UpdateRelease(
    string TagName,
    SemanticVersion Version,
    bool IsPrerelease,
    Uri SetupAssetApiUrl,
    Uri ChecksumsAssetApiUrl)
{
    public string DisplayVersion => Version.ToString();
}

public sealed record UpdateCheckResult(UpdateRelease? Release, string Message)
{
    public bool IsUpdateAvailable => Release is not null;
}

public sealed record UpdateInstaller(string Path, string ExpectedSha256);

public sealed class UpdateAuthenticationException(string message) : Exception(message);

/// <summary>GitHub's request limit was reached (the anonymous limit is per hour and per address).</summary>
public sealed class UpdateRateLimitException(string message) : Exception(message);
