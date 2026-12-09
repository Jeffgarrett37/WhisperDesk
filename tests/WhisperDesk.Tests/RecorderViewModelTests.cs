using Microsoft.Extensions.Logging.Abstractions;
using System.Windows;
using WhisperDesk.App.Converters;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Audio.Models;
using WhisperDesk.Audio.Monitoring;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Tests;

public sealed class LevelHistoryTests
{
    [Fact]
    public void ANewBuffer_IsTwentyBarsOfSilence()
    {
        var buffer = new LevelHistoryBuffer();

        Assert.Equal(20, buffer.Capacity);
        Assert.Equal(0, buffer.Count);
        Assert.All(buffer.Snapshot(), sample => Assert.Equal(0f, sample));
    }

    [Fact]
    public void Samples_AppearNewestLast_PaddedWithSilenceAtTheOldEnd()
    {
        var buffer = new LevelHistoryBuffer(5);
        buffer.Add(0.1f);
        buffer.Add(0.2f);

        Assert.Equal([0f, 0f, 0f, 0.1f, 0.2f], buffer.Snapshot());
        Assert.Equal(2, buffer.Count);
    }

    [Fact]
    public void WhenFull_TheOldestSampleFallsOff()
    {
        var buffer = new LevelHistoryBuffer(3);
        for (var index = 1; index <= 5; index++)
        {
            buffer.Add(index / 10f);
        }

        Assert.Equal([0.3f, 0.4f, 0.5f], buffer.Snapshot());
        Assert.Equal(3, buffer.Count);
    }

    [Fact]
    public void OutOfRangeAndNaNSamples_AreClamped()
    {
        var buffer = new LevelHistoryBuffer(3);
        buffer.Add(5f);
        buffer.Add(-1f);
        buffer.Add(float.NaN);

        Assert.Equal([1f, 0f, 0f], buffer.Snapshot());
    }

    [Fact]
    public void Clear_EmptiesTheBuffer()
    {
        var buffer = new LevelHistoryBuffer(3);
        buffer.Add(0.5f);
        buffer.Clear();

        Assert.Equal(0, buffer.Count);
        Assert.Equal([0f, 0f, 0f], buffer.Snapshot());
    }

    [Fact]
    public void ToBars_ScalesByDecibels_KeepsAMinimumStub_AndFlagsTheNewestThreeAsRecent()
    {
        var buffer = new LevelHistoryBuffer();
        for (var index = 0; index < 20; index++)
        {
            buffer.Add(index == 19 ? 1f : 0.1f);
        }

        var bars = buffer.ToBars();

        Assert.Equal(20, bars.Count);
        Assert.Equal(2.0 / 3.0, bars[0].Fraction, 3);
        Assert.Equal(1.0, bars[19].Fraction, 3);
        Assert.Equal(17, bars.Count(bar => !bar.IsRecent));
        Assert.All(bars.Skip(17), bar => Assert.True(bar.IsRecent));
        Assert.False(bars[16].IsRecent);
    }

    [Fact]
    public void ToBars_SilenceIsStillAVisibleStub()
    {
        var bars = new LevelHistoryBuffer().ToBars();

        Assert.All(bars, bar => Assert.Equal(0.04, bar.Fraction, 3));
    }
}

public sealed class LevelSamplerTests
{
    [Fact]
    public void TheFirstOfferSamplesImmediately()
    {
        var sampler = new LevelSampler();

        Assert.True(sampler.TryTake(1_000, 0.4f, out var sample));
        Assert.Equal(0.4f, sample);
    }

    [Fact]
    public void Samples_AreSpacedByAboutOneHundredTwentyMilliseconds()
    {
        var sampler = new LevelSampler();
        sampler.TryTake(1_000, 0.1f, out _);

        Assert.False(sampler.TryTake(1_040, 0.1f, out _));
        Assert.False(sampler.TryTake(1_080, 0.1f, out _));
        Assert.False(sampler.TryTake(1_119, 0.1f, out _));
        Assert.True(sampler.TryTake(1_120, 0.1f, out _));
    }

    [Fact]
    public void ASampleKeepsTheLoudestPeakSeenSinceTheLastOne()
    {
        var sampler = new LevelSampler();
        sampler.TryTake(0, 0.1f, out _);

        sampler.TryTake(40, 0.9f, out _);
        sampler.TryTake(80, 0.2f, out _);
        Assert.True(sampler.TryTake(125, 0.05f, out var sample));
        Assert.Equal(0.9f, sample);

        sampler.TryTake(160, 0.3f, out _);
        Assert.True(sampler.TryTake(250, 0.1f, out var next));
        Assert.Equal(0.3f, next);
    }

    [Fact]
    public void Reset_MakesTheNextOfferDue()
    {
        var sampler = new LevelSampler();
        sampler.TryTake(0, 0.5f, out _);
        sampler.Reset();

        Assert.True(sampler.TryTake(10, 0.2f, out var sample));
        Assert.Equal(0.2f, sample);
    }
}

public sealed class InputMonitorPolicyTests
{
    private static readonly AudioDeviceInfo Mic = new("mic-1", "Mic");
    private static readonly AudioDeviceInfo Output = new("out-1", "Speakers");
    private static readonly ProcessApplicationInfo App = new(77, "zoom", "Zoom Meetings", "Zoom Meetings", null);

    private static InputMonitorTarget? Decide(
        bool setup = true,
        bool away = false,
        bool suspended = false,
        bool micTest = true,
        AudioDeviceInfo? mic = null,
        ComputerAudioMode mode = ComputerAudioMode.None,
        AudioDeviceInfo? output = null,
        ProcessApplicationInfo? app = null) =>
        InputMonitorPolicy.Decide(setup, away, suspended, micTest, mic, mode, output, app);

    [Fact]
    public void ASelectedMicrophone_IsMonitored()
    {
        Assert.Equal(new InputMonitorTarget("mic-1", ComputerAudioMode.None, null, null), Decide(mic: Mic));
    }

    [Fact]
    public void SystemMode_AddsTheOutputEndpoint_AndProcessModeTheProcess()
    {
        Assert.Equal(
            new InputMonitorTarget("mic-1", ComputerAudioMode.System, "out-1", null),
            Decide(mic: Mic, mode: ComputerAudioMode.System, output: Output));
        Assert.Equal(
            new InputMonitorTarget(null, ComputerAudioMode.Process, null, 77),
            Decide(mode: ComputerAudioMode.Process, app: App));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void NothingRuns_WhenTheSetupViewIsHidden_TheWindowIsAway_OrARecordingIsStarting(bool setup, bool away, bool suspended)
    {
        Assert.Null(Decide(setup, away, suspended, mic: Mic, mode: ComputerAudioMode.System, output: Output));
    }

    [Fact]
    public void NoSelectableSource_MeansNoMonitor()
    {
        Assert.Null(Decide(mic: AudioDeviceInfo.None));
        Assert.Null(Decide(mic: null));
        Assert.Null(Decide(mode: ComputerAudioMode.System, output: null));
        Assert.Null(Decide(mode: ComputerAudioMode.Process, app: null));
    }

    [Fact]
    public void WithoutTheMicTest_TheMicrophoneIsNeverMonitored_ButComputerAudioStillIs()
    {
        Assert.Null(Decide(micTest: false, mic: Mic));
        Assert.Equal(
            new InputMonitorTarget(null, ComputerAudioMode.System, "out-1", null),
            Decide(micTest: false, mic: Mic, mode: ComputerAudioMode.System, output: Output));
        Assert.Equal(
            new InputMonitorTarget(null, ComputerAudioMode.Process, null, 77),
            Decide(micTest: false, mic: Mic, mode: ComputerAudioMode.Process, app: App));
    }

    [Fact]
    public void AnUnavailableDevice_IsNotMonitored()
    {
        var gone = new AudioDeviceInfo("mic-gone", "Gone", IsAvailable: false);

        Assert.Null(Decide(mic: gone));
        Assert.Equal(new InputMonitorTarget("mic-1", ComputerAudioMode.None, null, null), Decide(mic: Mic, mode: ComputerAudioMode.System, output: new AudioDeviceInfo("o", "O", IsAvailable: false)));
    }
}

public sealed class RecorderTextTests
{
    [Theory]
    [InlineData(ComputerAudioMode.None, "None")]
    [InlineData(ComputerAudioMode.System, "All system audio")]
    [InlineData(ComputerAudioMode.Process, "Specific application")]
    public void ComputerModeLabel_UsesTheSegmentedControlsWords(ComputerAudioMode mode, string expected)
    {
        Assert.Equal(expected, RecorderText.ComputerModeLabel(mode));
    }

    [Theory]
    [InlineData(true, ComputerAudioMode.Process, "Zoom Meetings", null, "Capturing · mic + Zoom Meetings")]
    [InlineData(true, ComputerAudioMode.System, null, "Speakers", "Capturing · mic + Speakers")]
    [InlineData(true, ComputerAudioMode.System, null, null, "Capturing · mic + system audio")]
    [InlineData(true, ComputerAudioMode.None, null, null, "Capturing · mic")]
    [InlineData(false, ComputerAudioMode.Process, "Teams", null, "Capturing · Teams")]
    [InlineData(false, ComputerAudioMode.None, null, null, "Capturing")]
    public void CapturingSummary_NamesTheLiveSources(bool mic, ComputerAudioMode mode, string? app, string? output, string expected)
    {
        Assert.Equal(expected, RecorderText.CapturingSummary(mic, mode, app, output));
    }

    [Theory]
    [InlineData(@"C:\Users\x\AppData\Local\WhisperDesk\Recordings\2026-12-01_14-06-22", "2026-12-01 14:06:22")]
    [InlineData(@"C:\r\2026-12-01_14-06-22_2\", "2026-12-01 14:06:22")]
    [InlineData(@"C:\r\not-a-session", "New recording")]
    [InlineData(null, "New recording")]
    [InlineData("", "New recording")]
    public void LiveRecordingName_ReadsTheSessionFolderTimestamp(string? destination, string expected)
    {
        Assert.Equal(expected, RecorderText.LiveRecordingName(destination));
    }

    [Fact]
    public void LiveMeterLabel_AndDecibelReadout_FollowTheMock()
    {
        Assert.Equal("Microphone — Shure MV7", RecorderText.LiveMeterLabel("Microphone", "Shure MV7"));
        Assert.Equal("Computer", RecorderText.LiveMeterLabel("Computer", " "));
        Assert.Equal("\u221214 dB", RecorderText.DecibelReadout(0.2f));
        Assert.Equal("\u2212\u221E dB", RecorderText.DecibelReadout(0f));
    }

    [Theory]
    [InlineData(24, 24, "", false, "24 recordings")]
    [InlineData(1, 1, "", false, "1 recording")]
    [InlineData(0, 0, "", false, "No recordings yet")]
    [InlineData(3, 24, "aluminum", false, "3 of 24 match \u201Caluminum\u201D")]
    [InlineData(0, 24, "  zzz ", true, "0 of 24 match \u201Czzz\u201D")]
    [InlineData(5, 24, "", true, "5 of 24 recordings")]
    public void LibraryStatus_ReadsLikeTheMock(int shown, int total, string query, bool tags, string expected)
    {
        Assert.Equal(expected, RecorderText.LibraryStatus(shown, total, query, tags));
    }
}

public sealed class RecordingRowTests
{
    private static RecordingListItemViewModel Row(Action<RecordingMetadata>? configure = null)
    {
        var metadata = new RecordingMetadata
        {
            Id = "r1",
            CreatedAt = new DateTimeOffset(2026, 11, 30, 15, 31, 0, TimeSpan.Zero),
            Name = "11-30 Interview",
            State = RecordingState.Completed,
            DurationMs = 309_000,
            Microphone = new MicrophoneMetadata { Enabled = true, File = "mic.wav" },
            ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
        };
        configure?.Invoke(metadata);
        return new RecordingListItemViewModel(new RecordingCatalogItem(@"C:\r\r1", metadata));
    }

    [Fact]
    public void ARecordingWithoutATranscript_ShowsANeutralNoTranscriptChip()
    {
        var chips = Row().Chips;

        Assert.Equal([new RowChip("No transcript", RowChipKind.Neutral)], chips);
    }

    [Fact]
    public void StatusChip_PicksTheKindFromTheTranscriptState()
    {
        Assert.Equal(new RowChip("Transcribed", RowChipKind.Success), RecordingListItemViewModel.StatusChip(false, null, TranscriptStatus.Complete));
        Assert.Equal(new RowChip("Partial transcript", RowChipKind.Warning), RecordingListItemViewModel.StatusChip(false, null, TranscriptStatus.Partial));
        Assert.Equal(new RowChip("No transcript", RowChipKind.Neutral), RecordingListItemViewModel.StatusChip(false, null, null));
    }

    [Fact]
    public void Transcribing_BeatsAStoredStatus_AndShowsLiveProgressWhenKnown()
    {
        Assert.Equal(new RowChip("Transcribing 62%", RowChipKind.Accent), RecordingListItemViewModel.StatusChip(true, 0.62, TranscriptStatus.Complete));
        Assert.Equal(new RowChip("Transcribing", RowChipKind.Accent), RecordingListItemViewModel.StatusChip(true, null, null));
        Assert.Equal(new RowChip("Transcribing 100%", RowChipKind.Accent), RecordingListItemViewModel.StatusChip(true, 1.7, null));
    }

    [Fact]
    public void Chips_AreRecoveredStatusTagsThenImported_InThatOrder()
    {
        var row = Row(metadata =>
        {
            metadata.Recovered = true;
            metadata.Tags.AddRange(["interview", "client"]);
            metadata.ImportedAudio = new ImportedAudioMetadata { OriginalFileName = "board.mp4", Extension = ".mp4" };
        });
        row.TranscriptStatus = TranscriptStatus.Complete;

        Assert.Equal(
            [
                new RowChip("Recovered", RowChipKind.Warning),
                new RowChip("Transcribed", RowChipKind.Success),
                new RowChip("interview", RowChipKind.Neutral),
                new RowChip("client", RowChipKind.Neutral),
                new RowChip("Imported", RowChipKind.Neutral),
            ],
            row.Chips);
    }

    [Fact]
    public void TheChipList_FollowsLiveTranscriptionChanges()
    {
        var row = Row();
        var changed = new List<string?>();
        row.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        row.IsTranscribing = true;
        row.TranscribingFraction = 0.25;

        Assert.Equal("Transcribing 25%", row.Chips[0].Text);
        Assert.Contains(nameof(RecordingListItemViewModel.Chips), changed);
    }

    [Theory]
    [InlineData(309, "5m 09s")]
    [InlineData(2171, "36m 11s")]
    [InlineData(42, "42s")]
    [InlineData(0, "0s")]
    [InlineData(60, "1m 00s")]
    [InlineData(3905, "1h 05m")]
    public void FormatDurationWords_MatchesTheMock(int seconds, string expected)
    {
        Assert.Equal(expected, RecordingListItemViewModel.FormatDurationWords(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void FormatMeta_IsDayMonthTimeDot_Duration()
    {
        var meta = RecordingListItemViewModel.FormatMeta(new DateTime(2026, 11, 30, 15, 31, 0), TimeSpan.FromSeconds(309));

        Assert.EndsWith("15:31 · 5m 09s", meta, StringComparison.Ordinal);
        Assert.StartsWith("30 ", meta, StringComparison.Ordinal);
    }

    [Fact]
    public void TagFilterChipLabel_GainsAnXWhileSelected()
    {
        var filter = new TagFilterViewModel("interview", 3);
        var changed = new List<string?>();
        filter.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        Assert.Equal("interview", filter.ChipLabel);
        filter.IsSelected = true;

        Assert.Equal("interview ×", filter.ChipLabel);
        Assert.Contains(nameof(TagFilterViewModel.ChipLabel), changed);
    }

    [Fact]
    public void FractionToLength_ScalesByTheParameter_AndClamps()
    {
        var converter = new FractionToLengthConverter();

        Assert.Equal(23.0, converter.Convert(0.5, typeof(double), "46", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(46.0, converter.Convert(3.0, typeof(double), 46.0, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(0.0, converter.Convert("bad", typeof(double), "46", System.Globalization.CultureInfo.InvariantCulture));
    }
}

public sealed class RecorderViewModelTests
{
    private static readonly AudioDeviceInfo Mic = new("mic-1", "Shure MV7");
    private static readonly AudioDeviceInfo Output = new("out-1", "Speakers");

    private static async Task WaitUntilAsync(Func<bool> condition, string because)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new Xunit.Sdk.XunitException($"Timed out waiting for: {because}");
            }

            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task SelectingASource_HandsTheMonitorATarget_ThatFollowsTheComputerMode()
    {
        var monitor = new FakeInputLevelMonitor();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor);

        fixture.ViewModel.SelectedMicrophone = Mic;
        Assert.Empty(monitor.Targets);
        fixture.ViewModel.ToggleMicTestCommand.Execute(null);
        Assert.Equal(new InputMonitorTarget("mic-1", ComputerAudioMode.None, null, null), monitor.Targets.Last());

        fixture.ViewModel.SelectedOutputDevice = Output;
        fixture.ViewModel.ComputerAudioMode = ComputerAudioMode.System;
        Assert.Equal(new InputMonitorTarget("mic-1", ComputerAudioMode.System, "out-1", null), monitor.Targets.Last());
    }

    [Fact]
    public async Task AnUnchangedTarget_IsNotResent()
    {
        var monitor = new FakeInputLevelMonitor();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor);
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.IsMicTestActive = true;
        var count = monitor.Targets.Count;

        fixture.ViewModel.SelectedMicrophone = Mic with { FriendlyName = "Renamed" };
        fixture.ViewModel.ComputerAudioMode = ComputerAudioMode.None;

        Assert.Equal(count, monitor.Targets.Count);
    }

    [Fact]
    public async Task OpeningSettings_StopsTheMeters_AndClosingThemResumesThem()
    {
        var monitor = new FakeInputLevelMonitor();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor);
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.SelectedOutputDevice = Output;
        fixture.ViewModel.ComputerAudioMode = ComputerAudioMode.System;
        fixture.ViewModel.IsMicTestActive = true;

        fixture.ViewModel.IsSettingsVisible = true;
        Assert.Null(monitor.Targets.Last());
        Assert.False(fixture.ViewModel.IsMicTestActive);

        // The computer meter resumes; the microphone test does not turn itself back on.
        fixture.ViewModel.IsSettingsVisible = false;
        Assert.Equal(new InputMonitorTarget(null, ComputerAudioMode.System, "out-1", null), monitor.Targets.Last());
    }

    [Fact]
    public async Task AMinimisedWindow_RunsNoMeters()
    {
        var monitor = new FakeInputLevelMonitor();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor);
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.SelectedOutputDevice = Output;
        fixture.ViewModel.ComputerAudioMode = ComputerAudioMode.System;
        fixture.ViewModel.IsMicTestActive = true;

        fixture.ViewModel.WindowState = WindowState.Minimized;
        Assert.Null(monitor.Targets.Last());
        Assert.False(fixture.ViewModel.IsMicTestActive);

        fixture.ViewModel.WindowState = WindowState.Normal;
        Assert.Equal(new InputMonitorTarget(null, ComputerAudioMode.System, "out-1", null), monitor.Targets.Last());
    }

    [Fact]
    public async Task AWindowHiddenToTheTray_RunsNoMeters_AndShowingItResumesThem()
    {
        var monitor = new FakeInputLevelMonitor();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor);
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.SelectedOutputDevice = Output;
        fixture.ViewModel.ComputerAudioMode = ComputerAudioMode.System;
        fixture.ViewModel.IsMicTestActive = true;
        Assert.Equal(new InputMonitorTarget("mic-1", ComputerAudioMode.System, "out-1", null), monitor.Targets.Last());

        fixture.ViewModel.SetHiddenToTray(true);
        Assert.Null(monitor.Targets.Last());
        Assert.False(fixture.ViewModel.IsMicTestActive);

        fixture.ViewModel.SetHiddenToTray(false);
        Assert.Equal(new InputMonitorTarget(null, ComputerAudioMode.System, "out-1", null), monitor.Targets.Last());
    }

    [Fact]
    public async Task OpeningARecording_StopsTheMeters()
    {
        var monitor = new FakeInputLevelMonitor();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor);
        var recording = await fixture.CreateCompletedRecordingAsync("Done");
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.IsMicTestActive = true;
        Assert.NotNull(monitor.Targets.Last());

        await fixture.SelectRecordingAsync(recording);

        Assert.Null(monitor.Targets.Last());
        Assert.False(fixture.ViewModel.IsMicTestActive);
    }

    [Fact]
    public async Task StartRecording_StopsAndAwaitsTheMonitor_BeforeTheServiceOpensAnything()
    {
        var events = new List<string>();
        var monitor = new FakeInputLevelMonitor(events) { StopGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor);
        fixture.RecordingService.OnStart = () => events.Add("recording:start");
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.IsMicTestActive = true;
        events.Clear();

        var start = fixture.ViewModel.StartRecordingCommand.ExecuteAsync(null);

        // The monitor's stop has begun but not finished, so the recording must not have started.
        Assert.Contains("monitor:stop-begin", events);
        Assert.DoesNotContain("recording:start", events);
        Assert.False(start.IsCompleted);

        monitor.StopGate.SetResult();
        await start;

        Assert.True(
            events.IndexOf("monitor:stop-end") < events.IndexOf("recording:start"),
            $"expected the monitor to finish stopping before the recording started, got: {string.Join(", ", events)}");
        Assert.Equal(RecordingState.Recording, fixture.ViewModel.CurrentState);
    }

    [Fact]
    public async Task WhileRecording_NoTargetIsEverHandedToTheMonitor()
    {
        var monitor = new FakeInputLevelMonitor();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor);
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.IsMicTestActive = true;
        await fixture.ViewModel.StartRecordingCommand.ExecuteAsync(null);
        Assert.False(fixture.ViewModel.IsMicTestActive);
        var afterStart = monitor.Targets.Count;

        fixture.ViewModel.SelectedOutputDevice = Output;
        fixture.ViewModel.ComputerAudioMode = ComputerAudioMode.System;
        fixture.ViewModel.WindowState = WindowState.Minimized;
        fixture.ViewModel.WindowState = WindowState.Normal;
        fixture.ViewModel.IsSettingsVisible = true;
        fixture.ViewModel.IsSettingsVisible = false;
        fixture.ViewModel.RefreshLiveValues();

        Assert.Null(monitor.Targets.Last());
        Assert.All(monitor.Targets.Skip(afterStart), Assert.Null);
        Assert.True(fixture.ViewModel.IsCaptureActive);
    }

    [Fact]
    public async Task AFailedStart_ReturnsToSetup_AndTheMetersResume()
    {
        var monitor = new FakeInputLevelMonitor();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor);
        fixture.RecordingService.StartFailure = new InvalidOperationException("No selected audio source could be opened.");
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.SelectedOutputDevice = Output;
        fixture.ViewModel.ComputerAudioMode = ComputerAudioMode.System;
        fixture.ViewModel.IsMicTestActive = true;

        await fixture.ViewModel.StartRecordingCommand.ExecuteAsync(null);

        Assert.Equal(RecordingState.Error, fixture.ViewModel.CurrentState);
        Assert.Contains("No selected audio source", fixture.ViewModel.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(new InputMonitorTarget(null, ComputerAudioMode.System, "out-1", null), monitor.Targets.Last());
        Assert.False(fixture.ViewModel.IsMicTestActive);
    }

    [Fact]
    public async Task AMonitorThatFailsToStop_NeverBlocksTheRecording()
    {
        var events = new List<string>();
        var monitor = new FakeInputLevelMonitor(events) { StopFailure = new InvalidOperationException("device hung") };
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor);
        fixture.RecordingService.OnStart = () => events.Add("recording:start");
        fixture.ViewModel.SelectedMicrophone = Mic;

        await fixture.ViewModel.StartRecordingCommand.ExecuteAsync(null);

        Assert.Contains("recording:start", events);
        Assert.Equal(RecordingState.Recording, fixture.ViewModel.CurrentState);
        Assert.Null(fixture.ViewModel.ErrorMessage);
    }

    [Fact]
    public async Task WithTheRealMonitor_EveryMeterCaptureIsClosedBeforeTheRecordingServiceStarts()
    {
        var endpoints = new FakeEndpointFactory();
        var mic = endpoints.Add("mic-1");
        var output = endpoints.Add("out-1");
        await using var monitor = new InputLevelMonitor(
            NullLogger<InputLevelMonitor>.Instance, endpoints, new FakeProcessLoopbackFactory(), TimeSpan.FromMilliseconds(15));
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor);
        var micClosedAtStart = false;
        var outputClosedAtStart = false;
        var micDeviceReleasedAtStart = false;
        fixture.RecordingService.OnStart = () =>
        {
            micClosedAtStart = mic.Disposed;
            outputClosedAtStart = output.Disposed;
            micDeviceReleasedAtStart = endpoints.DeviceFor("mic-1").Disposed;
        };
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.SelectedOutputDevice = Output;
        fixture.ViewModel.ComputerAudioMode = ComputerAudioMode.System;
        fixture.ViewModel.IsMicTestActive = true;
        await WaitUntilAsync(() => mic.StartCalled && output.StartCalled, "both meter captures running");

        await fixture.ViewModel.StartRecordingCommand.ExecuteAsync(null);

        Assert.True(micClosedAtStart, "the microphone meter was still open when the recording service started");
        Assert.True(outputClosedAtStart, "the loopback meter was still open when the recording service started");
        Assert.True(micDeviceReleasedAtStart);
        Assert.False(monitor.IsRunning);
    }

    [Fact]
    public async Task IdleMeters_ShowTheMonitorsLevels_AndADashWhenASourceHasNone()
    {
        var monitor = new FakeInputLevelMonitor
        {
            Levels = new InputLevels(0.125f, InputMeterState.Live, 0f, InputMeterState.Unavailable),
        };
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor);
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.IsMicTestActive = true;

        fixture.ViewModel.RefreshLiveValues();

        Assert.Equal("\u221218", fixture.ViewModel.MicrophoneIdleText);
        Assert.Equal(AudioLevel.ToFraction(0.125f), fixture.ViewModel.MicrophoneIdleFraction, 3);
        Assert.Equal("\u2014", fixture.ViewModel.ComputerIdleText);
        Assert.Equal(0.0, fixture.ViewModel.ComputerIdleFraction);
    }

    [Fact]
    public async Task TheMicTest_IsOffAtLaunch_AndTheMicrophoneMeterShowsADash()
    {
        var monitor = new FakeInputLevelMonitor
        {
            Levels = new InputLevels(0.125f, InputMeterState.Live, 0f, InputMeterState.Unavailable),
        };
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor);
        fixture.ViewModel.SelectedMicrophone = Mic;

        fixture.ViewModel.RefreshLiveValues();

        Assert.False(fixture.ViewModel.IsMicTestActive);
        Assert.Empty(monitor.Targets);
        Assert.Equal("\u2014", fixture.ViewModel.MicrophoneIdleText);
        Assert.Equal(0.0, fixture.ViewModel.MicrophoneIdleFraction);
    }

    [Fact]
    public async Task TheMicTestToggle_NeedsARealAvailableMicrophone()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(new FakeInputLevelMonitor());

        fixture.ViewModel.SelectedMicrophone = AudioDeviceInfo.None;
        Assert.False(fixture.ViewModel.ToggleMicTestCommand.CanExecute(null));
        fixture.ViewModel.SelectedMicrophone = Mic with { IsAvailable = false };
        Assert.False(fixture.ViewModel.ToggleMicTestCommand.CanExecute(null));
        fixture.ViewModel.SelectedMicrophone = Mic;
        Assert.True(fixture.ViewModel.ToggleMicTestCommand.CanExecute(null));

        fixture.ViewModel.ToggleMicTestCommand.Execute(null);
        Assert.True(fixture.ViewModel.IsMicTestActive);
        fixture.ViewModel.SelectedMicrophone = AudioDeviceInfo.None;
        Assert.False(fixture.ViewModel.IsMicTestActive);
    }

    [Fact]
    public async Task TheMicTest_SwitchesItselfOffAfterThirtySeconds()
    {
        var clock = new ManualTimeProvider();
        var monitor = new FakeInputLevelMonitor();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(monitor, timeProvider: clock);
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.ToggleMicTestCommand.Execute(null);
        Assert.NotNull(monitor.Targets.Last());

        clock.Advance(TimeSpan.FromSeconds(29));
        fixture.ViewModel.RefreshLiveValues();
        Assert.True(fixture.ViewModel.IsMicTestActive);

        clock.Advance(TimeSpan.FromSeconds(1));
        fixture.ViewModel.RefreshLiveValues();
        Assert.False(fixture.ViewModel.IsMicTestActive);
        Assert.Null(monitor.Targets.Last());
        Assert.Equal("\u2014", fixture.ViewModel.MicrophoneIdleText);
    }

    [Fact]
    public async Task TurningTheMicTestOffAndOnAgain_RestartsTheThirtySeconds()
    {
        var clock = new ManualTimeProvider();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(new FakeInputLevelMonitor(), timeProvider: clock);
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.ToggleMicTestCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(20));
        fixture.ViewModel.ToggleMicTestCommand.Execute(null);
        fixture.ViewModel.ToggleMicTestCommand.Execute(null);

        clock.Advance(TimeSpan.FromSeconds(20));
        fixture.ViewModel.RefreshLiveValues();

        Assert.True(fixture.ViewModel.IsMicTestActive);
    }

    private static NoOpAudioDeviceService TwoMicrophones(string? defaultId) => new()
    {
        Microphones = [new("mic-a", "Built-in mic"), new("mic-b", "Headset mic")],
        Outputs = [new("out-1", "Speakers")],
        DefaultMicrophoneId = defaultId,
    };

    [Fact]
    public async Task AMissingSavedMicrophone_FallsBackToTheWindowsDefault_AndTheChoiceIsSaved()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(deviceService: TwoMicrophones("mic-b"));
        var saved = await fixture.SettingsStore.LoadAsync();
        saved.SelectedMicrophoneDeviceId = "mic-gone";
        saved.SelectedMicrophoneFriendlyName = "Old USB mic";

        await fixture.ViewModel.InitializeAsync();

        Assert.Equal("mic-b", fixture.ViewModel.SelectedMicrophone?.Id);
        Assert.Equal("Old USB mic is unavailable. Using Headset mic.", fixture.ViewModel.SelectionNotice);
        Assert.DoesNotContain(fixture.ViewModel.Microphones, device => !device.IsAvailable);
        var persisted = await fixture.SettingsStore.LoadAsync();
        Assert.Equal("mic-b", persisted.SelectedMicrophoneDeviceId);
        Assert.Equal("Headset mic", persisted.SelectedMicrophoneFriendlyName);
    }

    [Fact]
    public async Task AFallbackMicrophone_IsKept_WhenTheOldDeviceComesBack()
    {
        var devices = TwoMicrophones("mic-b");
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(deviceService: devices);
        var saved = await fixture.SettingsStore.LoadAsync();
        saved.SelectedMicrophoneDeviceId = "mic-gone";
        saved.SelectedMicrophoneFriendlyName = "Old USB mic";
        await fixture.ViewModel.InitializeAsync();

        devices.Microphones = [new("mic-gone", "Old USB mic"), .. devices.Microphones];
        await fixture.ViewModel.RefreshDevicesCommand.ExecuteAsync(null);

        Assert.Equal("mic-b", fixture.ViewModel.SelectedMicrophone?.Id);
        Assert.Null(fixture.ViewModel.SelectionNotice);
    }

    [Fact]
    public async Task AMicrophoneThatDisappearsWhileTheAppRuns_IsReplacedOnRefresh()
    {
        var devices = TwoMicrophones(defaultId: "mic-a");
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(deviceService: devices);
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.SelectedMicrophone = fixture.ViewModel.Microphones.Single(device => device.Id == "mic-b");
        Assert.Null(fixture.ViewModel.SelectionNotice);

        devices.Microphones = [devices.Microphones[0]];
        await fixture.ViewModel.RefreshDevicesCommand.ExecuteAsync(null);

        Assert.Equal("mic-a", fixture.ViewModel.SelectedMicrophone?.Id);
        Assert.Equal("Headset mic is unavailable. Using Built-in mic.", fixture.ViewModel.SelectionNotice);
        Assert.Equal("mic-a", (await fixture.SettingsStore.LoadAsync()).SelectedMicrophoneDeviceId);
    }

    [Fact]
    public async Task PickingADeviceByHand_ClearsTheSelectionNotice_AndItCanBeDismissed()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(deviceService: TwoMicrophones("mic-b"));
        var saved = await fixture.SettingsStore.LoadAsync();
        saved.SelectedMicrophoneDeviceId = "mic-gone";
        await fixture.ViewModel.InitializeAsync();
        Assert.NotNull(fixture.ViewModel.SelectionNotice);

        fixture.ViewModel.SelectedMicrophone = fixture.ViewModel.Microphones.Single(device => device.Id == "mic-a");
        Assert.Null(fixture.ViewModel.SelectionNotice);

        fixture.ViewModel.SelectionNotice = "something";
        fixture.ViewModel.SelectedOutputDevice = new AudioDeviceInfo("out-2", "Other");
        Assert.Null(fixture.ViewModel.SelectionNotice);

        fixture.ViewModel.SelectionNotice = "something";
        fixture.ViewModel.DismissSelectionNoticeCommand.Execute(null);
        Assert.Null(fixture.ViewModel.SelectionNotice);
    }

    [Fact]
    public async Task TheChips_FollowTheSelection()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();

        fixture.ViewModel.SelectedMicrophone = AudioDeviceInfo.None;
        Assert.Equal("Off", fixture.ViewModel.MicrophoneChipText);
        fixture.ViewModel.SelectedMicrophone = Mic;
        Assert.Equal("On", fixture.ViewModel.MicrophoneChipText);

        Assert.Equal("None", fixture.ViewModel.ComputerModeLabel);
        Assert.False(fixture.ViewModel.IsComputerAudioOn);
        fixture.ViewModel.ComputerAudioMode = ComputerAudioMode.Process;
        Assert.Equal("Specific application", fixture.ViewModel.ComputerModeLabel);
        Assert.True(fixture.ViewModel.IsComputerAudioOn);
    }

    [Fact]
    public async Task WhileRecording_TheGraphsFillOneSamplePerPoll_AndResetAfterwards()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        fixture.RecordingService.ProgressOverride = new RecordingProgress(
            RecordingState.Recording,
            TimeSpan.FromSeconds(461),
            0.5f,
            0.1f,
            true,
            true,
            "Recording",
            @"C:\r\2026-12-01_14-06-22");
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.ComputerAudioMode = ComputerAudioMode.Process;
        fixture.ViewModel.SelectedApplication = new ProcessApplicationInfo(77, "zoom", "Zoom Meetings", "Zoom Meetings", null);
        await fixture.ViewModel.StartRecordingCommand.ExecuteAsync(null);

        fixture.ViewModel.RefreshLiveValues();

        Assert.Equal(20, fixture.ViewModel.MicrophoneLevelBars.Count);
        Assert.Equal(AudioLevel.ToFraction(0.5f), fixture.ViewModel.MicrophoneLevelBars[19].Fraction, 3);
        Assert.True(fixture.ViewModel.MicrophoneLevelBars[19].IsRecent);
        Assert.Equal(AudioLevel.ToFraction(0.1f), fixture.ViewModel.ComputerLevelBars[19].Fraction, 3);
        Assert.Equal("\u22126 dB", fixture.ViewModel.MicrophoneDbText);
        Assert.Equal("\u221220 dB", fixture.ViewModel.ComputerDbText);
        Assert.Equal("Microphone — Shure MV7", fixture.ViewModel.MicrophoneLiveLabel);
        Assert.Equal("Computer — Zoom Meetings", fixture.ViewModel.ComputerLiveLabel);
        Assert.Equal("2026-12-01 14:06:22", fixture.ViewModel.LiveRecordingName);
        Assert.Equal("Capturing · mic + Zoom Meetings", fixture.ViewModel.CapturingSummary);
        Assert.Equal("00:07:41", fixture.ViewModel.ElapsedText);

        fixture.RecordingService.SetState(RecordingState.Completed);
        fixture.ViewModel.RefreshLiveValues();

        Assert.Empty(fixture.ViewModel.MicrophoneLevelBars);
        Assert.False(fixture.ViewModel.IsCaptureActive);
    }

    [Fact]
    public async Task LibraryStatusLine_SortLabel_AndSortCommand_FollowTheLibrary()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        await fixture.CreateCompletedRecordingAsync("Weekly Standup", DateTimeOffset.Now.AddHours(-2));
        await fixture.CreateCompletedRecordingAsync("Sprint Planning", DateTimeOffset.Now);
        await fixture.ViewModel.InitializeAsync();

        Assert.Equal("2 recordings", fixture.ViewModel.LibraryStatusLine);
        Assert.Equal("Newest", fixture.ViewModel.SortOrderLabel);

        fixture.ViewModel.LibrarySearchText = "standup";
        Assert.Equal("1 of 2 match \u201Cstandup\u201D", fixture.ViewModel.LibraryStatusLine);

        fixture.ViewModel.LibrarySearchText = string.Empty;
        fixture.ViewModel.SetSortOrderCommand.Execute(RecordingSortOrder.Oldest);
        Assert.Equal(RecordingSortOrder.Oldest, fixture.ViewModel.LibrarySortOrder);
        Assert.Equal("Oldest", fixture.ViewModel.SortOrderLabel);
        Assert.Equal("Weekly Standup", fixture.ViewModel.Recordings[0].NameLabel);
    }

    [Fact]
    public async Task OnlyTheOpenRecordingsRowIsCurrent()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        var first = await fixture.CreateCompletedRecordingAsync("First", DateTimeOffset.Now.AddHours(-2));
        await fixture.CreateCompletedRecordingAsync("Second", DateTimeOffset.Now);
        await fixture.ViewModel.InitializeAsync();
        Assert.All(fixture.ViewModel.Recordings, row => Assert.False(row.IsCurrent));

        await fixture.SelectRecordingAsync(first);

        Assert.Equal(["First"], fixture.ViewModel.Recordings.Where(row => row.IsCurrent).Select(row => row.NameLabel));

        fixture.ViewModel.NewRecordingCommand.Execute(null);
        Assert.All(fixture.ViewModel.Recordings, row => Assert.False(row.IsCurrent));
    }

    [Fact]
    public async Task ARunningTranscription_ShowsOnTheOpenRecordingsRow_AndClearsWhenItEnds()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Interview");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        var row = fixture.ViewModel.Recordings.Single();

        fixture.ViewModel.Transcription.IsTranscribing = true;
        fixture.ViewModel.Transcription.IsProgressIndeterminate = false;
        fixture.ViewModel.Transcription.ProgressValue = 0.62;

        Assert.Equal("Transcribing 62%", row.Chips.First(chip => chip.Kind == RowChipKind.Accent).Text);

        fixture.ViewModel.Transcription.IsTranscribing = false;

        Assert.DoesNotContain(row.Chips, chip => chip.Kind == RowChipKind.Accent);
    }

    [Fact]
    public async Task ANewRowAfterAReload_KeepsTheRunningTranscriptionChip()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Interview");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        fixture.ViewModel.Transcription.IsProgressIndeterminate = true;
        fixture.ViewModel.Transcription.IsTranscribing = true;

        fixture.ViewModel.RecordingName = "Interview (renamed)";
        await fixture.ViewModel.RenameRecordingCommand.ExecuteAsync(null);

        Assert.Equal("Transcribing", fixture.ViewModel.Recordings.Single().Chips[0].Text);
    }
}

public sealed class PillRadiusConverterTests
{
    [Theory]
    [InlineData(56.0, 28.0)]
    [InlineData(24.0, 12.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(double.PositiveInfinity, 0.0)]
    public void RadiusIsHalfTheHeight(double height, double expected)
    {
        var converter = new WhisperDesk.App.Controls.PillRadiusConverter();

        var radius = (CornerRadius)converter.Convert(height, typeof(CornerRadius), null!, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(new CornerRadius(expected), radius);
    }
}
