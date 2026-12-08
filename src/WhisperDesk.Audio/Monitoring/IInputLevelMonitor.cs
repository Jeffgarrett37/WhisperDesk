using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Monitoring;

/// <summary>What the recorder setup meters should listen to; null ids mean that source is not monitored.</summary>
/// <param name="MicrophoneDeviceId">The capture endpoint id, or null for no microphone.</param>
/// <param name="ComputerMode">None, all system audio (loopback), or one application (process loopback).</param>
/// <param name="OutputDeviceId">The render endpoint to loop back, in <see cref="ComputerAudioMode.System"/>.</param>
/// <param name="ProcessId">The application whose audio to follow, in <see cref="ComputerAudioMode.Process"/>.</param>
public sealed record InputMonitorTarget(
    string? MicrophoneDeviceId,
    ComputerAudioMode ComputerMode,
    string? OutputDeviceId,
    int? ProcessId);

/// <summary>Whether a meter has a live source behind it.</summary>
public enum InputMeterState
{
    /// <summary>Nothing is being monitored for this source.</summary>
    Off,

    /// <summary>The source is open and its level is real.</summary>
    Live,

    /// <summary>The source could not be opened or dropped; the view shows a dash.</summary>
    Unavailable,
}

/// <summary>An immutable snapshot of both idle meters: linear peaks (0..1) and whether each is live.</summary>
public readonly record struct InputLevels(
    float Microphone,
    InputMeterState MicrophoneState,
    float Computer,
    InputMeterState ComputerState)
{
    public static InputLevels Silent { get; } = new(0f, InputMeterState.Off, 0f, InputMeterState.Off);
}

/// <summary>
/// Level meters for the recorder setup screen: opens the selected microphone and computer source
/// without writing anything, so the user can see signal before pressing record. It runs only while the
/// owner says so (<see cref="SetTarget"/> with a target), and the owner must <see cref="StopAsync"/> it
/// before a recording opens any capture of its own.
/// </summary>
public interface IInputLevelMonitor : IAsyncDisposable
{
    /// <summary>The current decayed peaks. Cheap and thread-safe; poll it from the UI timer.</summary>
    InputLevels Levels { get; }

    /// <summary>True while any capture is open or being opened.</summary>
    bool IsRunning { get; }

    /// <summary>
    /// Points the monitor at a new target. A non-null target is applied after a short debounce so rapid
    /// selection changes open one set of captures; null stops the captures straight away. Returns
    /// immediately; failures are logged by the monitor and surface only as
    /// <see cref="InputMeterState.Unavailable"/>.
    /// </summary>
    void SetTarget(InputMonitorTarget? target);

    /// <summary>
    /// Cancels anything pending and closes every capture. When the task completes nothing is open and any
    /// earlier <see cref="SetTarget"/> that had not applied yet never will. Never throws for a device
    /// that is slow or broken to close.
    /// </summary>
    Task StopAsync();
}
