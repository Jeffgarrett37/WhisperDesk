namespace WhisperDesk.App.Services;

/// <summary>Draws the user's attention to the window without stealing focus.</summary>
public interface IWindowAlertService
{
    /// <summary>Flashes the taskbar button once (a no-op if the window is not yet shown).</summary>
    void FlashTaskbarOnce();
}
