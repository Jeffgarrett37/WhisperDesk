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
    TimeSpan? AutoStopRemaining = null);

/// <summary>
/// The endpoint a live source is bound to, so the recording view can offer a device picker.
/// <paramref name="CanSwitch"/> is false for a source that follows an application rather than a device.
/// <paramref name="Disconnected"/> is true from an unexpected stop until the source is running again.
/// </summary>
public sealed record SourceDeviceStatus(string? DeviceId, string? DeviceName, bool CanSwitch, bool Disconnected);
