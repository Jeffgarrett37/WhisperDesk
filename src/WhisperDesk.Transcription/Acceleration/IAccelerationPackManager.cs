using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Acceleration;

/// <summary>
/// Manages the optional, out-of-installer CUDA 13 native runtime pack under
/// <c>%LOCALAPPDATA%\WhisperDesk\Runtimes</c>. Downloads are explicit, hash-verified,
/// cancellable, and staged through a <c>.part</c> path exactly like <see cref="IModelManager"/>.
/// </summary>
public interface IAccelerationPackManager
{
    /// <summary>The pinned pack version; kept in lockstep with the managed Whisper.net package.</summary>
    string PackVersion { get; }

    bool IsInstalled { get; }

    Task DownloadAsync(
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(CancellationToken cancellationToken = default);
}
