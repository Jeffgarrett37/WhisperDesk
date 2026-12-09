using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Extensions.Logging;
using WhisperDesk.App.Services;
using WhisperDesk.App.ViewModels;

namespace WhisperDesk.App.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel viewModel;
    private readonly ILogger<MainWindow> logger;
    private readonly IAppLifetime appLifetime;
    private bool closeApproved;
    private bool shutdownStarted;
    private Rect? hiddenRestoreBounds;
    private bool hiddenMaximized;
    private int programmaticScrollDepth;
    private object? lastFollowedTurn;
    private object? lastFollowedSegment;

    public MainWindow(MainWindowViewModel viewModel, ILogger<MainWindow> logger, IAppLifetime appLifetime)
    {
        this.appLifetime = appLifetime;
        this.viewModel = viewModel;
        this.logger = logger;
        DataContext = viewModel;
        InitializeComponent();
        viewModel.ShowWindowRequested += OnShowWindowRequested;
        viewModel.Transcription.PlayingRowChanged += OnPlayingRowChanged;
        viewModel.Transcription.ScrollToPlayingRequested += OnScrollToPlayingRequested;
    }

    private void OnShowWindowRequested(object? sender, EventArgs e)
    {
        _ = sender;
        _ = e;
        ShowFromTray();
    }

    /// <summary>
    /// Turns a key press in a shortcut box into a captured combination (presentation plumbing: the view
    /// model validates it and owns the setting). Tab passes through so the box never traps keyboard focus.
    /// </summary>
    private void OnHotkeyCaptureKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: HotkeySettingViewModel setting })
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (key == Key.Tab && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0)
        {
            return;
        }

        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.DeadCharProcessed or Key.None)
        {
            return;
        }

        viewModel.CaptureHotkey(setting, (int)modifiers, KeyInterop.VirtualKeyFromKey(key));
    }

    private async void OnSaveUpdateTokenClick(object sender, RoutedEventArgs e)
    {
        _ = sender;
        viewModel.SetUpdateToken(UpdateTokenPasswordBox.Password);
        await viewModel.SaveUpdateTokenAsync();
        UpdateTokenPasswordBox.Clear();
    }

    private async void OnClearUpdateTokenClick(object sender, RoutedEventArgs e)
    {
        _ = sender;
        UpdateTokenPasswordBox.Clear();
        await viewModel.ClearUpdateTokenAsync();
    }

    /// <summary>Puts the caret in a tag's rename box when it appears (focus only; no logic).</summary>
    private void OnTagRenameBoxVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox box && e.NewValue is true)
        {
            Dispatcher.BeginInvoke(() =>
            {
                box.Focus();
                box.SelectAll();
            }, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void OnPlaybackScrubStarted(object sender, DragStartedEventArgs e)
    {
        _ = sender;
        _ = e;
        viewModel.BeginPlaybackScrub();
    }

    private void OnPlaybackScrubCompleted(object sender, DragCompletedEventArgs e)
    {
        _ = sender;
        _ = e;
        viewModel.EndPlaybackScrub();
    }

    /// <summary>
    /// Scrolls the transcript reading view's newly-selected turn/segment into view. This is presentation
    /// logic only (no business logic): the view model owns which item is selected (search matches, seeks,
    /// speaker reassignment), and <see cref="ListBox.ScrollIntoView(object)"/> has no view-model equivalent.
    /// </summary>
    private void OnTranscriptListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _ = e;
        if (sender is ListBox { SelectedItem: { } item } list)
        {
            list.ScrollIntoView(item);
        }
    }

    // ---- Following playback (presentation plumbing only) -------------------------------------------
    // Which row is playing and whether following is paused are TranscriptionViewModel state. This code
    // only turns "the playing row changed" into a scroll, and real user input into PauseFollowing().

    private TranscriptionViewModel Transcript => viewModel.Transcription;

    private void OnPlayingRowChanged(object? sender, EventArgs e)
    {
        _ = sender;
        _ = e;
        if (Transcript.IsFollowingPlayback && Transcript.IsPlaybackActive)
        {
            FollowPlayingRow(force: false);
        }
    }

    private void OnScrollToPlayingRequested(object? sender, EventArgs e)
    {
        _ = sender;
        _ = e;
        FollowPlayingRow(force: true);
    }

    /// <summary>
    /// Brings the playing paragraph (Speakers view) or segment (Segments view) into view without
    /// stealing focus: nothing happens when it is already fully visible, and otherwise it is placed about
    /// a third of the way down the viewport instead of <see cref="ListBox.ScrollIntoView(object)"/>'s edge
    /// snapping. A paragraph is followed once per paragraph, so a long one is not re-aligned on every
    /// segment inside it; <paramref name="force"/> (the Back to playing button) follows regardless.
    /// </summary>
    private void FollowPlayingRow(bool force, bool allowRetry = true)
    {
        var speakerView = Transcript.IsSpeakerView;
        var list = speakerView ? TurnList : SegmentList;
        object? item = speakerView ? Transcript.PlayingTurn : Transcript.PlayingSegment;
        if (item is null || !list.IsVisible)
        {
            return;
        }

        ref var lastFollowed = ref speakerView ? ref lastFollowedTurn : ref lastFollowedSegment;
        if (!force && ReferenceEquals(lastFollowed, item))
        {
            return;
        }

        lastFollowed = item;
        programmaticScrollDepth++;
        try
        {
            var scroll = FindDescendant<ScrollViewer>(list);
            if (scroll is null)
            {
                return;
            }

            if (ContainerBounds(list, scroll, item) is { } visible && visible.Top >= 0 && visible.Bottom <= scroll.ViewportHeight)
            {
                return;
            }

            // Realize the container (virtualized lists only create the rows in view), then place it.
            list.ScrollIntoView(item);
            list.UpdateLayout();
            if (ContainerBounds(list, scroll, item) is { } realized)
            {
                scroll.ScrollToVerticalOffset(Math.Max(0, scroll.VerticalOffset + realized.Top - (scroll.ViewportHeight / 3)));
                scroll.UpdateLayout();
            }

            if (allowRetry)
            {
                // A long jump lands among rows the virtualizing panel has only estimated; once they are
                // measured the offset can shift. One check after layout settles puts the row back in view.
                _ = Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    () =>
                    {
                        if (Transcript.IsFollowingPlayback && ReferenceEquals(item, speakerView ? Transcript.PlayingTurn : Transcript.PlayingSegment))
                        {
                            FollowPlayingRow(force: true, allowRetry: false);
                        }
                    });
            }
        }
        finally
        {
            programmaticScrollDepth--;
        }
    }

    private static Rect? ContainerBounds(ListBox list, ScrollViewer scroll, object item)
    {
        if (list.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement container || !container.IsLoaded)
        {
            return null;
        }

        var top = container.TransformToAncestor(scroll).Transform(new Point(0, 0)).Y;
        return new Rect(0, top, container.ActualWidth, container.ActualHeight);
    }

    private void OnTranscriptListUserScroll(object sender, MouseWheelEventArgs e)
    {
        _ = sender;
        _ = e;
        Transcript.PauseFollowing();
    }

    private void OnTranscriptListPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _ = sender;

        // Dragging the scrollbar thumb or clicking its track is the other way to scroll by hand; a
        // click in a paragraph or on a timestamp is not.
        if (e.OriginalSource is DependencyObject source && FindAncestor<ScrollBar>(source) is not null)
        {
            Transcript.PauseFollowing();
        }
    }

    private void OnTranscriptListPreviewKeyDown(object sender, KeyEventArgs e)
    {
        _ = sender;
        if (e.Key is Key.PageUp or Key.PageDown or Key.Up or Key.Down)
        {
            Transcript.PauseFollowing();
        }
    }

    /// <summary>
    /// Diagnostic trace for the "transcript jumps while playing" report: logs any scroll of more than
    /// 200 px at Debug level, noting whether it was the follow-scroll. Offsets only, never text. Debug
    /// level is below the default Information level; set WHISPERDESK_LOG_LEVEL=Debug to see it.
    /// </summary>
    private void OnTranscriptListScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (Math.Abs(e.VerticalChange) <= 200 || !logger.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        logger.LogDebug(
            "Transcript list {List} scrolled {Change:0} px to {Offset:0} (extent change {ExtentChange:0}, viewport {Viewport:0}); programmatic {Programmatic}, playing {Playing}, following {Following}",
            (sender as FrameworkElement)?.Name,
            e.VerticalChange,
            e.VerticalOffset,
            e.ExtentHeightChange,
            e.ViewportHeight,
            programmaticScrollDepth > 0,
            Transcript.IsPlaybackActive,
            Transcript.IsFollowingPlayback);
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static T? FindAncestor<T>(DependencyObject start) where T : DependencyObject
    {
        for (var current = start; current is not null; current = current is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(current)
            : LogicalTreeHelper.GetParent(current))
        {
            if (current is T match)
            {
                return match;
            }
        }

        return null;
    }

    /// <summary>
    /// Brings the window back from the notification area (or the taskbar) and to the front. Presentation
    /// only; the view model just learns that it is visible again so the idle meters can resume.
    /// </summary>
    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        hiddenRestoreBounds = null;
        viewModel.SetHiddenToTray(false);
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (closeApproved)
        {
            return;
        }

        e.Cancel = true;
        if (!appLifetime.IsExitRequested)
        {
            // Closing never exits: it hides to the notification area and a running recording carries on.
            // No notification of any kind is shown.
            hiddenRestoreBounds = CurrentRestoreBounds();
            hiddenMaximized = WindowState == WindowState.Maximized;
            Hide();
            viewModel.SetHiddenToTray(true);
            return;
        }

        if (shutdownStarted)
        {
            return;
        }

        shutdownStarted = true;
        IsEnabled = false;
        try
        {
            // A hidden window reports no meaningful placement, so use the last visible one.
            var useRemembered = !IsVisible && hiddenRestoreBounds is not null;
            var restoreBounds = useRemembered ? hiddenRestoreBounds!.Value : CurrentRestoreBounds();
            var maximized = useRemembered ? hiddenMaximized : WindowState == WindowState.Maximized;
            await viewModel.ShutdownAsync(restoreBounds, maximized);
        }
        finally
        {
            closeApproved = true;
            Close();
        }
    }

    private Rect CurrentRestoreBounds() => WindowState == WindowState.Normal
        ? new Rect(Left, Top, ActualWidth, ActualHeight)
        : RestoreBounds;
}
