namespace WhisperDesk.Core.Models;

public sealed record AudioDeviceInfo(
    string? Id,
    string FriendlyName,
    bool IsNone = false,
    bool IsAvailable = true,
    string? ContainerId = null)
{
    public static AudioDeviceInfo None { get; } = new(null, "None", IsNone: true);

    public string DisplayName => IsAvailable ? FriendlyName : $"{FriendlyName} (unavailable)";
}
