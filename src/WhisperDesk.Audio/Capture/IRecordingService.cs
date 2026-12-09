using WhisperDesk.Audio.Models;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Capture;

public interface IRecordingService : IAsyncDisposable
{
    RecordingProgress Progress { get; }

    RecordingCatalogItem? LastRecording { get; }

    Task StartAsync(RecordingRequest request, CancellationToken cancellationToken = default);

    Task<RecordingCatalogItem?> StopAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Rebinds the microphone or the computer-audio track to another endpoint while recording. The
    /// same <c>mic.wav</c>/<c>computer.wav</c> continues and any gap is written as silence on the shared
    /// timeline. Valid only in <see cref="RecordingState.Recording"/>; the computer-audio track can be
    /// switched only in all-system mode (a process-loopback track follows the application).
    /// </summary>
    Task<SourceSwitchResult> SwitchSourceDeviceAsync(
        RecordingSourceKind source,
        AudioDeviceInfo device,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Drops a marker at the recording's current elapsed time. Valid only in
    /// <see cref="RecordingState.Recording"/>; returns <c>null</c> (a no-op) otherwise. The markers are
    /// saved into <c>recording.json</c> when the recording is finalized.
    /// </summary>
    RecordingMarker? AddMarker();

    void Reset();
}

/// <summary>The outcome of <see cref="IRecordingService.SwitchSourceDeviceAsync"/>.</summary>
public sealed record SourceSwitchResult(bool Succeeded, string? Error);
