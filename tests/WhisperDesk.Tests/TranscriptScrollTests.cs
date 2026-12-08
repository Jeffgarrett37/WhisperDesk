using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WhisperDesk.App.ViewModels;
using WhisperDesk.App.Views;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Tests;

/// <summary>
/// Headless, real-window checks of the transcript reading list's scroll behaviour while audio plays.
/// They host the real <see cref="MainWindow"/> (real XAML, real themes, real view models over in-memory
/// fakes) off-screen on an STA dispatcher thread. One test runs every scenario because a process can
/// host only one <see cref="Application"/>.
/// </summary>
public sealed class TranscriptScrollTests
{
    [Fact]
    public void ScrollingTheTranscriptWhilePlaying_IsNeverPulledBackByPlaybackTicks()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await RunAsync();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
                finally
                {
                    dispatcher.InvokeShutdown();
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static async Task RunAsync()
    {
        var themes = Path.Combine(RepositoryPaths.Root, "src", "WhisperDesk.App", "Themes");
        // pack://application:,,,/ URIs (the window icon) resolve against the entry assembly, which is the
        // test host here, so point them at the app assembly before the Application exists.
        typeof(Application)
            .GetField("_resourceAssembly", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .SetValue(null, typeof(MainWindow).Assembly);
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(Path.Combine(themes, "Light.xaml")) });
        application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = LooseXaml.ControlsUri() });

        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Long transcript");
        await fixture.TranscriptRepository.SaveAsync(recording.DirectoryPath, BuildLongTranscript(recording.Metadata.Id));
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        Assert.True(fixture.ViewModel.IsTranscriptPaneVisible);
        Assert.True(fixture.ViewModel.Transcription.Turns.Count > 50);

        var window = new MainWindow(fixture.ViewModel, Microsoft.Extensions.Logging.Abstractions.NullLogger<MainWindow>.Instance, new WhisperDesk.App.Services.AppLifetime())
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false,
            Left = -10000,
            Top = 0,
        };
        try
        {
            window.Show();
            window.UpdateLayout();
            Pump();

            // Playing: this is the state the owner reported the jump in.
            fixture.Playback.Play();
            fixture.ViewModel.RefreshLiveValues();

            var list = (ListBox)window.FindName("TurnList");
            Assert.True(list.IsVisible, "the Speakers list was not visible");
            var scroll = FindScrollViewer(list);
            Assert.NotNull(scroll);
            Assert.True(scroll.ScrollableHeight > 2000, $"not enough content to scroll ({scroll.ScrollableHeight})");

            await AssertScrollsForwardWithoutJumpingAsync(fixture, list, scroll, "playing, no focus");

            // Same again with a paragraph text box holding keyboard focus, the classic
            // RequestBringIntoView feeder.
            scroll.ScrollToVerticalOffset(0);
            Pump();
            // Rows are read-only text until clicked: open the first paragraph's editor, as a click would.
            fixture.ViewModel.Transcription.Turns[0].BeginEditCommand.Execute(null);
            Pump();
            var box = FindVisualChildren<TextBox>(list).First(candidate => candidate.IsVisible);
            box.Focus();
            Keyboard.Focus(box);
            Pump();
            await AssertScrollsForwardWithoutJumpingAsync(fixture, list, scroll, $"playing, a paragraph focused (focused={box.IsKeyboardFocused})");

            await FollowScenariosAsync(fixture, list, scroll);
        }
        finally
        {
            // The window's own close path runs the full app shutdown; mark it approved so Close() is plain.
            typeof(MainWindow)
                .GetField("closeApproved", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .SetValue(window, true);
            window.Close();
            application.Shutdown();
        }
    }

    /// <summary>
    /// Follow mode: playback moving to a far-away row scrolls it into view; a user wheel scroll pauses
    /// following and later row changes do not drag the list back; "Back to playing" resumes.
    /// </summary>
    private static async Task FollowScenariosAsync(MainWindowViewModelTests.Fixture fixture, ListBox list, ScrollViewer scroll)
    {
        var transcription = fixture.ViewModel.Transcription;
        scroll.ScrollToVerticalOffset(0);
        Pump(DispatcherPriority.Render);
        transcription.ResumeFollowingCommand.Execute(null);
        Assert.True(transcription.IsFollowingPlayback);

        // 1. Playback reaches a row far below the viewport: the list follows it.
        fixture.Playback.Seek(TimeSpan.FromSeconds(2_000));
        fixture.ViewModel.RefreshLiveValues();
        Pump(DispatcherPriority.Render);
        Assert.NotNull(transcription.PlayingTurn);
        Assert.True(scroll.VerticalOffset > 1000, $"following did not scroll to the playing row (offset {scroll.VerticalOffset:0})");
        Assert.True(IsInView(list, scroll, transcription.PlayingTurn), "the playing paragraph is not in view after following");
        Assert.False(transcription.IsBackToPlayingVisible);

        // 2. A real wheel scroll pauses following.
        scroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 120)
        {
            RoutedEvent = UIElement.PreviewMouseWheelEvent,
            Source = scroll,
        });
        scroll.ScrollToVerticalOffset(scroll.VerticalOffset - 600);
        Pump(DispatcherPriority.Render);
        Assert.False(transcription.IsFollowingPlayback);
        Assert.True(transcription.IsBackToPlayingVisible);

        // 3. The highlight keeps moving, but the list is left where the user put it.
        // A big jump into rows that were never realized lets the virtualizing panel replace its height
        // estimates with measured heights, which moves the offset a little; that is paused behaviour
        // too and is not input. Wait for it to settle, then check that nothing else moves the list.
        var parked = scroll.VerticalOffset;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            await Task.Delay(50);
            Pump();
            if (scroll.VerticalOffset == parked)
            {
                break;
            }

            parked = scroll.VerticalOffset;
        }

        fixture.Playback.Seek(TimeSpan.FromSeconds(2_400));
        fixture.ViewModel.RefreshLiveValues();
        Pump(DispatcherPriority.Render);
        await Task.Delay(100);
        Pump();
        Assert.Equal(parked, scroll.VerticalOffset);
        Assert.True(transcription.PlayingTurn!.IsPlaying);

        // 4. Back to playing resumes following and scrolls the playing row into view.
        transcription.ResumeFollowingCommand.Execute(null);
        Pump(DispatcherPriority.Render);
        Assert.True(transcription.IsFollowingPlayback);
        Assert.True(IsInView(list, scroll, transcription.PlayingTurn), "Back to playing did not bring the playing paragraph into view");
    }

    private static bool IsInView(ListBox list, ScrollViewer scroll, object? item)
    {
        if (item is null || list.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement container || !container.IsLoaded)
        {
            return false;
        }

        var top = container.TransformToAncestor(scroll).Transform(new Point(0, 0)).Y;
        return top < scroll.ViewportHeight && top + container.ActualHeight > 0;
    }

    private static async Task AssertScrollsForwardWithoutJumpingAsync(
        MainWindowViewModelTests.Fixture fixture,
        ListBox list,
        ScrollViewer scroll,
        string scenario)
    {
        var offsets = new List<double>();
        var position = TimeSpan.Zero;
        for (var step = 0; step < 80; step++)
        {
            // A real mouse-wheel notch routed through the ListBox, then a layout pass.
            scroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = scroll,
            });
            Pump(DispatcherPriority.Render);

            // Two playback ticks per wheel notch, the way the 40 ms Background timer interleaves.
            for (var tick = 0; tick < 2; tick++)
            {
                position += TimeSpan.FromMilliseconds(40);
                fixture.Playback.Seek(position);
                fixture.ViewModel.RefreshLiveValues();
                // Let the view model's own 40 ms Background timer fire as well.
                await Task.Delay(20);
                Pump();
            }

            offsets.Add(scroll.VerticalOffset);
        }

        Assert.True(offsets[^1] > 1000, $"[{scenario}] the wheel input did not scroll the list (ended at {offsets[^1]:0})");
        for (var index = 1; index < offsets.Count; index++)
        {
            Assert.True(
                offsets[index] >= offsets[index - 1],
                $"[{scenario}] offset jumped back from {offsets[index - 1]:0} to {offsets[index]:0} at step {index}");
        }
    }

    private static void Pump(DispatcherPriority priority = DispatcherPriority.Background) =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, priority);

    private static ScrollViewer? FindScrollViewer(DependencyObject root) =>
        FindVisualChildren<ScrollViewer>(root).FirstOrDefault();

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private static Transcript BuildLongTranscript(string recordingId)
    {
        var segments = new List<TranscriptSegment>();
        var random = new Random(7);
        var words = "the quick brown fox jumps over a lazy dog while we discuss quarterly planning and other things".Split(' ');
        for (var index = 0; index < 600; index++)
        {
            // Alternating blocks of four segments by source so each block becomes one speaker turn,
            // with widely varying text lengths so row heights vary as they do in a real transcript.
            var length = random.Next(8, 70);
            var text = string.Join(' ', Enumerable.Range(0, length).Select(_ => words[random.Next(words.Length)]));
            segments.Add(new TranscriptSegment
            {
                Id = $"seg-{index}",
                Source = (index / 4) % 2 == 0 ? TranscriptSource.You : TranscriptSource.Computer,
                Start = TimeSpan.FromSeconds(index * 5),
                End = TimeSpan.FromSeconds((index * 5) + 4),
                OriginalText = text,
                Text = text,
            });
        }

        var transcript = new Transcript
        {
            RecordingId = recordingId,
            GeneratedAt = DateTimeOffset.Now,
            Language = "auto",
            Status = TranscriptStatus.Complete,
            Segments = segments,
        };
        WhisperDesk.Transcription.TranscriptSpeakers.EnsureConsistent(transcript);
        return transcript;
    }
}
