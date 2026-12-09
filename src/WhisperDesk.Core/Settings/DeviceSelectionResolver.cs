using WhisperDesk.Core.Models;

namespace WhisperDesk.Core.Settings;

public sealed record DeviceSelectionResult(AudioDeviceInfo Selection, string? Notice);

public static class DeviceSelectionResolver
{
    /// <summary>
    /// Resolves the saved microphone. A missing one is replaced, for good, by the Windows default
    /// capture device (<paramref name="defaultId"/>) when it is listed, else the first real
    /// microphone, else None; the notice says what changed. No saved microphone stays None, silently.
    /// </summary>
    public static DeviceSelectionResult ResolveMicrophone(
        IReadOnlyList<AudioDeviceInfo> devices,
        string? selectedId,
        string? rememberedName,
        string? defaultId = null)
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

        var real = devices.Where(device => device is { IsNone: false, IsAvailable: true, Id.Length: > 0 }).ToArray();
        var fallback =
            (defaultId is null ? null : real.FirstOrDefault(device => string.Equals(device.Id, defaultId, StringComparison.Ordinal)))
            ?? real.FirstOrDefault()
            ?? AudioDeviceInfo.None;
        var oldName = rememberedName ?? "The previous microphone";
        var notice = fallback.IsNone
            ? $"{oldName} is unavailable. No microphone is selected."
            : $"{oldName} is unavailable. Using {fallback.FriendlyName}.";
        return new DeviceSelectionResult(fallback, notice);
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
