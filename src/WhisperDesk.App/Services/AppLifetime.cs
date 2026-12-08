using System.Windows;

namespace WhisperDesk.App.Services;

public sealed class AppLifetime : IAppLifetime
{
    private volatile bool exitRequested;

    public bool IsExitRequested => exitRequested;

    public void MarkExiting() => exitRequested = true;

    public void RequestExit()
    {
        exitRequested = true;
        var application = Application.Current;
        if (application is null)
        {
            return;
        }

        application.Dispatcher.BeginInvoke(() =>
        {
            if (application.MainWindow is { } window)
            {
                window.Close();
            }
            else
            {
                // Still starting up: there is no window whose close path could run.
                application.Shutdown();
            }
        });
    }
}
