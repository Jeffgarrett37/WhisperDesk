using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Models;

public sealed record RecordingProgress(
    RecordingState State,
    TimeSpan Elapsed,
    float MicrophoneLevel,
    float ComputerLevel,
    bool MicrophoneActive,
    bool ComputerActive,
    string Status,
    string? Destination,
    SourceDeviceStatus? MicrophoneDevice = null,
    SourceDeviceStatus? ComputerDevice = null,
    TimeSpan? AutoStopRemaining = null,
    int MarkerCount = 0);

/// <summary>
/// The endpoint a live source is bound to, so the recording view can offer a device picker.
/// <paramref name="CanSwitch"/> is false for a source that follows an application rather than a device.
/// <paramref name="Disconnected"/> is true from an unexpected stop until the source is running again.
/// </summary>
/// <param name="DeviceId">The bound endpoint id.</param>
/// <param name="DeviceName">The bound endpoint's friendly name.</param>
/// <param name="CanSwitch">Whether the source follows a device.</param>
/// <param name="Disconnected">Whether the source has lost its endpoint.</param>
/// <param name="RapidRedrop">
/// True while the source is in a run of rapid re-drops (its endpoint keeps reconnecting and dropping), so
/// the UI alerts on the first drop of the run only.
/// </param>
public sealed record SourceDeviceStatus(string? DeviceId, string? DeviceName, bool CanSwitch, bool Disconnected, bool RapidRedrop = false);
