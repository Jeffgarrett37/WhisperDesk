namespace WhisperDesk.App.Services;

/// <summary>
/// The single owner of "the application is really exiting". Closing the main window only hides it to
/// the notification area unless an exit has been requested here first.
/// </summary>
public interface IAppLifetime
{
    /// <summary>True once something has asked the application to genuinely exit.</summary>
    bool IsExitRequested { get; }

    /// <summary>
    /// Sets the flag only. Used by the updater and by Windows session end, which close the window
    /// themselves; the window's close path then runs the controlled shutdown instead of hiding.
    /// </summary>
    void MarkExiting();

    /// <summary>
    /// Sets the flag, then closes the main window on the UI thread so its existing controlled-shutdown
    /// path runs (this works on a hidden window): a running recording is stopped and finalised.
    /// </summary>
    void RequestExit();
}
