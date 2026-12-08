namespace WhisperDesk.App.Services;

/// <summary>The notification-area icon: shown once at startup and kept for the whole session.</summary>
public interface ITrayIconService : IDisposable
{
    /// <summary>Creates and shows the icon. Safe to call repeatedly.</summary>
    void Show();
}
