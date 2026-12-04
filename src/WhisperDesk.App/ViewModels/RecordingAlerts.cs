using System.Globalization;
using WhisperDesk.Audio.Models;

namespace WhisperDesk.App.ViewModels;

/// <summary>The wording of the banner shown above a live recording when a capture source has stopped.</summary>
public static class RecordingAlerts
{
    /// <summary>
    /// Null when every source is fine. Otherwise says which source stopped and what the user can do about
    /// it; the picker for each affected source opens inline below its meter. While no source at all is
    /// running, <paramref name="autoStopRemaining"/> adds the countdown to the automatic stop.
    /// </summary>
    public static string? Describe(SourceDeviceStatus? microphone, SourceDeviceStatus? computer, TimeSpan? autoStopRemaining = null)
    {
        var parts = new List<string>(2);
        var micLost = microphone is { Disconnected: true };
        var computerLost = computer is { Disconnected: true };

        if (micLost && computerLost && microphone!.CanSwitch && computer!.CanSwitch)
        {
            parts.Add("Microphone and computer audio disconnected — pick other devices or wait for them to come back.");
        }
        else
        {
            if (micLost)
            {
                parts.Add(SourceLost("Microphone", microphone!));
            }

            if (computerLost)
            {
                parts.Add(SourceLost("Computer audio", computer!));
            }
        }

        if (autoStopRemaining is { } remaining)
        {
            parts.Add($"Recording stops in {FormatCountdown(remaining)} unless a device is selected.");
        }

        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    public static string FormatCountdown(TimeSpan remaining)
    {
        var whole = (int)Math.Ceiling(Math.Max(0, remaining.TotalSeconds));
        return string.Create(CultureInfo.InvariantCulture, $"{whole / 60}:{whole % 60:00}");
    }

    private static string SourceLost(string title, SourceDeviceStatus status)
    {
        var name = string.IsNullOrWhiteSpace(status.DeviceName) ? string.Empty : $" ({status.DeviceName})";
        return status.CanSwitch
            ? $"{title} disconnected{name} — pick another device or wait for it to come back."
            : $"{title} stopped{name} — its track will be silent for the rest of the recording.";
    }
}
