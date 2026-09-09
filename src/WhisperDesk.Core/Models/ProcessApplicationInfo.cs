namespace WhisperDesk.Core.Models;

public sealed record ProcessApplicationInfo(
    int ProcessId,
    string ProcessName,
    string DisplayName,
    string WindowTitle,
    string? ExecutablePath)
{
    public string DisplayLabel => string.Equals(DisplayName, WindowTitle, StringComparison.OrdinalIgnoreCase)
        ? $"{DisplayName} ({ProcessName}, PID {ProcessId})"
        : $"{DisplayName} — {WindowTitle} (PID {ProcessId})";
}
