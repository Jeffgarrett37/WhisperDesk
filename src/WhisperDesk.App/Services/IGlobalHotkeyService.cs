namespace WhisperDesk.App.Services;

/// <summary>What a global hotkey does.</summary>
public enum HotkeyAction
{
    ToggleRecording,
    AddMarker,
}

/// <summary>Where a hotkey stands: not wanted, wanted but not yet registered, registered, or refused by Windows.</summary>
public enum HotkeyStatus
{
    /// <summary>Turned off (no gesture is configured).</summary>
    Off,

    /// <summary>Configured, but the window handle it registers on is not attached yet.</summary>
    Pending,

    /// <summary>Registered with Windows.</summary>
    Active,

    /// <summary>Windows refused it, normally because another application already owns the combination.</summary>
    Unavailable,
}

public sealed class HotkeyPressedEventArgs(HotkeyAction action) : EventArgs
{
    public HotkeyAction Action { get; } = action;
}

/// <summary>
/// System-wide hotkeys that fire even while the main window is hidden in the notification area.
/// Events arrive on the WPF UI thread.
/// </summary>
public interface IGlobalHotkeyService : IDisposable
{
    event EventHandler<HotkeyPressedEventArgs>? HotkeyPressed;

    /// <summary>Raised when a registration attempt changes a hotkey's <see cref="HotkeyStatus"/>.</summary>
    event EventHandler? StatusChanged;

    HotkeyStatus GetStatus(HotkeyAction action);

    /// <summary>
    /// Sets (or, with null, turns off) the gesture for an action and registers it straight away when
    /// attached. Returns the resulting status; any previous registration for the action is released first.
    /// </summary>
    HotkeyStatus Configure(HotkeyAction action, HotkeyGesture? gesture);

    /// <summary>Starts listening on the given window handle (it exists even while the window is hidden).</summary>
    void Attach(IntPtr windowHandle);
}
