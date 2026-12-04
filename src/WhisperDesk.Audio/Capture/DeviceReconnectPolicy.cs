using NAudio.CoreAudioApi;

namespace WhisperDesk.Audio.Capture;

/// <summary>
/// When a source's endpoint drops, decides when to look for it again and whether to put capture back
/// on it. Pure and clock-agnostic (the caller passes the session time) so the rules are testable
/// without hardware: probe every <see cref="ProbeInterval"/>; give up the moment the user picks another
/// device or the recording stops; never apply to a source that follows an application.
/// </summary>
internal sealed class DeviceReconnectPolicy
{
    public static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(2);

    private readonly object gate = new();
    private readonly TimeSpan interval;
    private string? targetDeviceId;
    private string? targetFriendlyName;
    private TimeSpan nextProbe;

    public DeviceReconnectPolicy(TimeSpan? probeInterval = null) => interval = probeInterval ?? ProbeInterval;

    public TimeSpan Interval => interval;

    public bool IsArmed
    {
        get
        {
            lock (gate)
            {
                return targetDeviceId is not null;
            }
        }
    }

    public string? TargetDeviceId
    {
        get
        {
            lock (gate)
            {
                return targetDeviceId;
            }
        }
    }

    public string? TargetFriendlyName
    {
        get
        {
            lock (gate)
            {
                return targetFriendlyName;
            }
        }
    }

    /// <summary>
    /// Starts watching for <paramref name="droppedDeviceId"/> to come back. Does nothing for a source
    /// that has no endpoint to return to (<paramref name="canSwitch"/> false, or no id).
    /// </summary>
    public void Arm(string? droppedDeviceId, string? friendlyName, bool canSwitch, TimeSpan now)
    {
        if (!canSwitch || string.IsNullOrEmpty(droppedDeviceId))
        {
            return;
        }

        lock (gate)
        {
            targetDeviceId = droppedDeviceId;
            targetFriendlyName = friendlyName;
            nextProbe = now + interval;
        }
    }

    /// <summary>The user chose another device, the endpoint came back, or the recording is ending.</summary>
    public void Cancel()
    {
        lock (gate)
        {
            targetDeviceId = null;
            targetFriendlyName = null;
        }
    }

    /// <summary>
    /// True when it is time to check whether the dropped endpoint is available again. Each true answer
    /// schedules the next one a full interval later, so a slow or failing probe is never hammered.
    /// </summary>
    public bool ShouldProbe(TimeSpan now, out string deviceId)
    {
        lock (gate)
        {
            if (targetDeviceId is null || now < nextProbe)
            {
                deviceId = string.Empty;
                return false;
            }

            nextProbe = now + interval;
            deviceId = targetDeviceId;
            return true;
        }
    }

    /// <summary>True while the policy still wants <paramref name="deviceId"/> (it has not been cancelled or retargeted).</summary>
    public bool Wants(string deviceId)
    {
        lock (gate)
        {
            return string.Equals(targetDeviceId, deviceId, StringComparison.OrdinalIgnoreCase);
        }
    }
}

/// <summary>Classifies why a recorder stopped, so a vanished device is handled quietly rather than as a fault.</summary>
internal static class CaptureFailure
{
    private const int DeviceInvalidated = unchecked((int)0x88890004);

    /// <summary>
    /// True for <c>AUDCLNT_E_DEVICE_INVALIDATED</c> (a device unplugged, disabled, or whose format changed).
    /// </summary>
    public static bool IsDeviceInvalidated(Exception? exception) =>
        exception is AudioDeviceDisconnectedException || (exception is not null && exception.HResult == DeviceInvalidated);
}
