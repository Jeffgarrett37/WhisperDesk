using System.Windows;
using Microsoft.Win32;
using WhisperDesk.App.ViewModels;
using WhisperDesk.App.Views;

namespace WhisperDesk.App.Services;

/// <summary>
/// Owns the WinForms <c>NotifyIcon</c>. It never raises a balloon or toast, never shows recording state
/// (the icon is always the microphone glyph), and is left to Windows to place, including in the overflow.
/// Its events arrive on the WPF UI thread, which pumps the icon's message window.
/// </summary>
public sealed class TrayIconService : ITrayIconService
{
    private readonly IAppLifetime appLifetime;
    private readonly MainWindowViewModel viewModel;
    private System.Windows.Forms.ToolStripMenuItem? recordItem;
    private System.Windows.Forms.ToolStripMenuItem? markerItem;
    private System.Windows.Forms.NotifyIcon? notifyIcon;
    private System.Windows.Forms.ContextMenuStrip? menu;
    private System.Drawing.Font? boldFont;
    private System.Drawing.Icon? currentIcon;
    private bool subscribed;

    public TrayIconService(IAppLifetime appLifetime, MainWindowViewModel viewModel)
    {
        this.appLifetime = appLifetime;
        this.viewModel = viewModel;
    }

    public void Show()
    {
        if (notifyIcon is not null)
        {
            return;
        }

        menu = new System.Windows.Forms.ContextMenuStrip();
        boldFont = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold);
        var open = new System.Windows.Forms.ToolStripMenuItem("Open WhisperDesk") { Font = boldFont };
        open.Click += (_, _) => OpenMainWindow();
        recordItem = new System.Windows.Forms.ToolStripMenuItem("Start recording");
        // The same command as the Record button and the record hotkey. It never shows the window to
        // start a recording (only when a running transcription blocks it, via ShowWindowRequested).
        recordItem.Click += (_, _) => viewModel.ToggleRecordingCommand.Execute(null);
        markerItem = new System.Windows.Forms.ToolStripMenuItem("Add marker");
        markerItem.Click += (_, _) => viewModel.AddMarkerCommand.Execute(null);
        var quit = new System.Windows.Forms.ToolStripMenuItem("Quit WhisperDesk");
        quit.Click += (_, _) => appLifetime.RequestExit();
        menu.Items.Add(open);
        menu.Items.Add(recordItem);
        menu.Items.Add(markerItem);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(quit);
        menu.Opening += (_, _) => RefreshRecordItem();

        currentIcon = RenderCurrent();
        notifyIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "WhisperDesk",
            Icon = currentIcon,
            ContextMenuStrip = menu,
        };
        notifyIcon.MouseClick += OnMouseClick;
        notifyIcon.DoubleClick += (_, _) => OpenMainWindow();
        notifyIcon.Visible = true;

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        subscribed = true;
    }

    public void Dispose()
    {
        if (subscribed)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            subscribed = false;
        }

        if (notifyIcon is not null)
        {
            // Hidden first, so Windows removes the icon now rather than leaving a ghost until a mouse-over.
            notifyIcon.Visible = false;
            notifyIcon.Dispose();
            notifyIcon = null;
        }

        menu?.Dispose();
        menu = null;
        recordItem = null;
        markerItem = null;
        boldFont?.Dispose();
        boldFont = null;
        currentIcon?.Dispose();
        currentIcon = null;
    }

    /// <summary>Brings the item's text and enabled state in line with the recorder just before the menu opens.</summary>
    private void RefreshRecordItem()
    {
        if (recordItem is null)
        {
            return;
        }

        recordItem.Text = viewModel.ToggleRecordingLabel;
        recordItem.Enabled = viewModel.CanToggleRecording;
        if (markerItem is not null)
        {
            markerItem.Enabled = viewModel.CanAddMarker;
        }
    }

    private static System.Drawing.Icon RenderCurrent() =>
        TrayIconRenderer.Render(System.Windows.Forms.SystemInformation.SmallIconSize.Width, TrayIconRenderer.SystemUsesLightTaskbar());

    private static void OpenMainWindow()
    {
        if (Application.Current?.MainWindow is MainWindow window)
        {
            window.ShowFromTray();
        }
    }

    private void OnMouseClick(object? sender, System.Windows.Forms.MouseEventArgs e)
    {
        if (e.Button == System.Windows.Forms.MouseButtons.Left)
        {
            OpenMainWindow();
        }
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General)
        {
            return;
        }

        // SystemEvents raises on its own thread; the NotifyIcon belongs to the UI thread.
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (notifyIcon is null)
            {
                return;
            }

            var next = RenderCurrent();
            var previous = currentIcon;
            notifyIcon.Icon = next;
            currentIcon = next;
            previous?.Dispose();
        });
    }
}
