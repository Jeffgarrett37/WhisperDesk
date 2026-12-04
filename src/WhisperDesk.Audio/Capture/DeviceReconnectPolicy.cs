using NAudio.CoreAudioApi;

namespace WhisperDesk.Audio.Capture;

/// <summary>
/// When a source's endpoint drops, decides when to look for it again and whether to put capture back
/// on it. Pure and clock-agnostic (the caller passes the session time) so the rules are testable
/// without hardware: probe every <see cref="ProbeInterval"/>; give up the moment the user picks another
/// device or the recording stops; never apply to a source that follows an application.
/// <para>
/// A flapping endpoint (a Bluetooth headset that reconnects and drops again) is backed off: when a source
/// drops within <see cref="RapidRedropWindow"/> of a successful reconnect, the probe interval for the
/// next attempt doubles (2, 4, 8, 16 s, capped at <see cref="MaxInterval"/>). It returns to the base
/// interval once a reconnected device has stayed up for <see cref="StableWindow"/> or the user picks a
/// device (<see cref="ResetBackoff"/>). Between the two windows the interval is left as it is.
/// </para>
/// </summary>
internal sealed class DeviceReconnectPolicy
{
    public static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(2);

    /// <summary>A drop this soon after a successful reconnect counts as a rapid re-drop.</summary>
    public static readonly TimeSpan RapidRedropWindow = TimeSpan.FromSeconds(10);

    /// <summary>A reconnected device that has stayed up this long ends a flapping run.</summary>
    public static readonly TimeSpan StableWindow = TimeSpan.FromSeconds(60);

    public static readonly TimeSpan MaxInterval = TimeSpan.FromSeconds(30);

    /// <summary>Rapid re-drops that still get their own session issue line; later ones are summarised once.</summary>
    public const int MaxReportedRapidRedrops = 3;

    private readonly object gate = new();
    private readonly TimeSpan interval;
    private readonly TimeSpan rapidWindow;
    private readonly TimeSpan stableWindow;
    private readonly TimeSpan maxInterval;
    private TimeSpan currentInterval;
    private TimeSpan? lastReconnectAt;
    private int rapidRedrops;
    private string? targetDeviceId;
    private string? targetFriendlyName;
    private TimeSpan nextProbe;

    /// <param name="probeInterval">The base probe interval; also what the back-off returns to.</param>
    /// <param name="rapidRedropWindow">Overrides <see cref="RapidRedropWindow"/> (tests).</param>
    /// <param name="stableWindow">Overrides <see cref="StableWindow"/> (tests).</param>
    /// <param name="maxInterval">Overrides <see cref="MaxInterval"/> (tests).</param>
    public DeviceReconnectPolicy(
        TimeSpan? probeInterval = null,
        TimeSpan? rapidRedropWindow = null,
        TimeSpan? stableWindow = null,
        TimeSpan? maxInterval = null)
    {
        interval = probeInterval ?? ProbeInterval;
        rapidWindow = rapidRedropWindow ?? RapidRedropWindow;
        this.stableWindow = stableWindow ?? StableWindow;
        this.maxInterval = maxInterval ?? MaxInterval;
        currentInterval = interval;
    }

    /// <summary>The base probe interval.</summary>
    public TimeSpan Interval => interval;

    /// <summary>The interval the next probe is scheduled after, including any back-off.</summary>
    public TimeSpan CurrentInterval
    {
        get
        {
            lock (gate)
            {
                return currentInterval;
            }
        }
    }

    /// <summary>Consecutive rapid re-drops in the current flapping run (0 when not flapping).</summary>
    public int RapidRedrops
    {
        get
        {
            lock (gate)
            {
                return rapidRedrops;
            }
        }
    }

    /// <summary>True once a run of rapid re-drops has gone past the ones that are individually reported.</summary>
    public bool IsFlapping
    {
        get
        {
            lock (gate)
            {
                return rapidRedrops > MaxReportedRapidRedrops;
            }
        }
    }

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
    /// that has no endpoint to return to (<paramref name="canSwitch"/> false, or no id). Applies the
    /// back-off: a drop within the rapid window of the last reconnect doubles the interval, a drop after a
    /// device stayed up for the stable window starts over from the base interval.
    /// </summary>
    public void Arm(string? droppedDeviceId, string? friendlyName, bool canSwitch, TimeSpan now)
    {
        if (!canSwitch || string.IsNullOrEmpty(droppedDeviceId))
        {
            return;
        }

        lock (gate)
        {
            if (lastReconnectAt is { } reconnectedAt)
            {
                var uptime = now - reconnectedAt;
                if (uptime < rapidWindow)
                {
                    rapidRedrops++;
                    var doubled = TimeSpan.FromTicks(currentInterval.Ticks * 2);
                    currentInterval = doubled > maxInterval ? maxInterval : doubled;
                }
                else if (uptime >= stableWindow)
                {
                    ResetBackoffCore();
                }

                lastReconnectAt = null;
            }

            targetDeviceId = droppedDeviceId;
            targetFriendlyName = friendlyName;
            nextProbe = now + currentInterval;
        }
    }

    /// <summary>Notes that the dropped endpoint was successfully reconnected automatically at <paramref name="now"/>.</summary>
    public void NoteReconnected(TimeSpan now)
    {
        lock (gate)
        {
            lastReconnectAt = now;
        }
    }

    /// <summary>The user picked a device: whatever flapping came before is forgotten.</summary>
    public void ResetBackoff()
    {
        lock (gate)
        {
            ResetBackoffCore();
            lastReconnectAt = null;
        }
    }

    private void ResetBackoffCore()
    {
        currentInterval = interval;
        rapidRedrops = 0;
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

            nextProbe = now + currentInterval;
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
