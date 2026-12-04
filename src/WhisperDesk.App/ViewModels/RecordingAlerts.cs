using WhisperDesk.Audio.Models;

namespace WhisperDesk.App.ViewModels;

/// <summary>The wording of the banner shown above a live recording when a capture device has dropped.</summary>
public static class RecordingAlerts
{
    /// <summary>
    /// Null when every source is fine. Otherwise says which source lost its device and what the user can do
    /// about it; the picker for each affected source opens inline below its meter.
    /// </summary>
    public static string? Describe(SourceDeviceStatus? microphone, SourceDeviceStatus? computer)
    {
        var micLost = microphone is { Disconnected: true };
        var computerLost = computer is { Disconnected: true };
        if (!micLost && !computerLost)
        {
            return null;
        }

        if (micLost && computerLost)
        {
            return "Microphone and computer audio disconnected — pick other devices or wait for them to come back.";
        }

        return micLost
            ? $"Microphone disconnected{NameSuffix(microphone)} — pick another device or wait for it to come back."
            : $"Computer audio disconnected{NameSuffix(computer)} — pick another device or wait for it to come back.";
    }

    private static string NameSuffix(SourceDeviceStatus? status) =>
        string.IsNullOrWhiteSpace(status?.DeviceName) ? string.Empty : $" ({status.DeviceName})";
}
