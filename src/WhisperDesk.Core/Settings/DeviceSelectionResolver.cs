using WhisperDesk.Core.Models;

namespace WhisperDesk.Core.Settings;

public sealed record DeviceSelectionResult(AudioDeviceInfo Selection, string? Notice);

public static class DeviceSelectionResolver
{
    public static DeviceSelectionResult ResolveMicrophone(
        IReadOnlyList<AudioDeviceInfo> devices,
        string? selectedId,
        string? rememberedName)
    {
        if (string.IsNullOrWhiteSpace(selectedId))
        {
            return new DeviceSelectionResult(AudioDeviceInfo.None, null);
        }

        var match = devices.FirstOrDefault(device => string.Equals(device.Id, selectedId, StringComparison.Ordinal));
        if (match is not null)
        {
            return new DeviceSelectionResult(match, null);
        }

        var unavailable = new AudioDeviceInfo(selectedId, rememberedName ?? "Previously selected microphone", IsAvailable: false);
        return new DeviceSelectionResult(unavailable, $"{unavailable.FriendlyName} is unavailable. Choose another microphone or None.");
    }

    public static DeviceSelectionResult ResolveOutput(
        IReadOnlyList<AudioDeviceInfo> devices,
        string? selectedId,
        string? rememberedName)
    {
        var match = devices.FirstOrDefault(device => string.Equals(device.Id, selectedId, StringComparison.Ordinal));
        if (match is not null)
        {
            return new DeviceSelectionResult(match, null);
        }

        var fallback = devices.Count > 0
            ? devices[0]
            : new AudioDeviceInfo(selectedId, rememberedName ?? "No output devices", IsAvailable: false);
        var notice = string.IsNullOrWhiteSpace(selectedId)
            ? null
            : $"{rememberedName ?? "The previous output device"} is unavailable. Using {fallback.FriendlyName}.";
        return new DeviceSelectionResult(fallback, notice);
    }
}
