using NAudio.CoreAudioApi;
using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Tests;

public sealed class DeviceRecoveryTests
{
    private static readonly TimeSpan FastProbe = TimeSpan.FromMilliseconds(80);

    [Fact]
    public void Policy_ProbesEveryTwoSeconds_AndOnlyWhileArmed()
    {
        var policy = new DeviceReconnectPolicy();
        Assert.Equal(TimeSpan.FromSeconds(2), policy.Interval);
        Assert.False(policy.ShouldProbe(TimeSpan.FromSeconds(100), out _));

        policy.Arm("mic-1", "Mic", canSwitch: true, now: TimeSpan.FromSeconds(10));

        Assert.True(policy.IsArmed);
        Assert.False(policy.ShouldProbe(TimeSpan.FromSeconds(11.9), out _));
        Assert.True(policy.ShouldProbe(TimeSpan.FromSeconds(12), out var id));
        Assert.Equal("mic-1", id);
        Assert.False(policy.ShouldProbe(TimeSpan.FromSeconds(13), out _));
        Assert.True(policy.ShouldProbe(TimeSpan.FromSeconds(14), out _));
    }

    [Fact]
    public async Task ReachingTheMaximumDuration_RequestsExactlyOneAutomaticStop()
    {
        using var temporary = new TemporaryDirectory();
        var requests = new List<string>();
        await using var harness = SessionHarness.Create(
            temporary,
            requestAutomaticStop: issue => { lock (requests) { requests.Add(issue); } },
            maxDuration: TimeSpan.FromMilliseconds(100));

        harness.Session.Start();
        await Task.Delay(TimeSpan.FromMilliseconds(600));

        lock (requests)
        {
            Assert.Equal([RecordingService.MaxDurationStopIssue], requests);
        }
    }

    [Fact]
    public void Policy_StopsWaiting_WhenCancelled_AsAUserPickDoes()
    {
        var policy = new DeviceReconnectPolicy();
        policy.Arm("mic-1", "Mic", canSwitch: true, now: TimeSpan.Zero);

        policy.Cancel();

        Assert.False(policy.IsArmed);
        Assert.False(policy.Wants("mic-1"));
        Assert.False(policy.ShouldProbe(TimeSpan.FromMinutes(5), out _));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("mic-1", false)]
    public void Policy_NeverArms_WhenThereIsNoEndpointToReturnTo(string? deviceId, bool canSwitch)
    {
        // A process-loopback track follows an application (canSwitch false) and a source with no id has
        // nothing to look for.
        var policy = new DeviceReconnectPolicy();

        policy.Arm(deviceId, "Name", canSwitch, TimeSpan.Zero);

        Assert.False(policy.IsArmed);
    }

    [Fact]
    public void Policy_DoublesTheProbeInterval_WhenASourceDropsSoonAfterReconnecting_UpToTheCap()
    {
        var policy = new DeviceReconnectPolicy();
        var now = TimeSpan.FromSeconds(100);
        policy.Arm("mic-1", "Mic", canSwitch: true, now);
        Assert.Equal(TimeSpan.FromSeconds(2), policy.CurrentInterval);
        Assert.Equal(0, policy.RapidRedrops);

        var expected = new[] { 4, 8, 16, 30, 30 };
        for (var cycle = 0; cycle < expected.Length; cycle++)
        {
            now += TimeSpan.FromSeconds(1);
            policy.NoteReconnected(now);
            now += TimeSpan.FromSeconds(9.9); // dropped again inside the 10 s window
            policy.Arm("mic-1", "Mic", canSwitch: true, now);
            Assert.Equal(TimeSpan.FromSeconds(expected[cycle]), policy.CurrentInterval);
            Assert.Equal(cycle + 1, policy.RapidRedrops);

            // The next probe really is scheduled that far out.
            Assert.False(policy.ShouldProbe(now + TimeSpan.FromSeconds(expected[cycle] - 0.1), out _));
            Assert.True(policy.ShouldProbe(now + TimeSpan.FromSeconds(expected[cycle]), out _));
        }

        Assert.True(policy.IsFlapping);
    }

    [Fact]
    public void Policy_ResetsTheBackoff_AfterTheDeviceStaysUp_OrTheUserPicks_ButNotInBetween()
    {
        var policy = new DeviceReconnectPolicy();
        var now = TimeSpan.FromSeconds(10);
        policy.Arm("mic-1", "Mic", canSwitch: true, now);
        for (var cycle = 0; cycle < 2; cycle++)
        {
            policy.NoteReconnected(now);
            now += TimeSpan.FromSeconds(3);
            policy.Arm("mic-1", "Mic", canSwitch: true, now);
        }

        Assert.Equal(TimeSpan.FromSeconds(8), policy.CurrentInterval);

        // Up for 30 s: neither a rapid re-drop nor stable, so nothing changes.
        policy.NoteReconnected(now);
        now += TimeSpan.FromSeconds(30);
        policy.Arm("mic-1", "Mic", canSwitch: true, now);
        Assert.Equal(TimeSpan.FromSeconds(8), policy.CurrentInterval);
        Assert.Equal(2, policy.RapidRedrops);

        // Up for a full minute: the run is over.
        policy.NoteReconnected(now);
        now += TimeSpan.FromSeconds(60);
        policy.Arm("mic-1", "Mic", canSwitch: true, now);
        Assert.Equal(TimeSpan.FromSeconds(2), policy.CurrentInterval);
        Assert.Equal(0, policy.RapidRedrops);
        Assert.False(policy.IsFlapping);

        // A user pick also clears it.
        policy.NoteReconnected(now);
        now += TimeSpan.FromSeconds(1);
        policy.Arm("mic-1", "Mic", canSwitch: true, now);
        Assert.Equal(TimeSpan.FromSeconds(4), policy.CurrentInterval);
        policy.ResetBackoff();
        Assert.Equal(TimeSpan.FromSeconds(2), policy.CurrentInterval);
        Assert.Equal(0, policy.RapidRedrops);
    }

    [Fact]
    public async Task AFlappingDevice_IsBackedOffAndSummarisedOnce_WhileTheMetadataStaysAccurate()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = SessionHarness.Create(
            temporary,
            rapidRedropWindow: TimeSpan.FromMinutes(1),
            stableUptime: TimeSpan.FromMinutes(2),
            maxReconnectInterval: TimeSpan.FromMilliseconds(320));
        harness.Factory.Add("mic-new");
        harness.Session.Start();
        var current = harness.Mic;
        current.Drop(new AudioDeviceDisconnectedException(unchecked((int)0x88890004)));
        Assert.False(harness.Session.GetDeviceStatus(RecordingSourceKind.Microphone)!.RapidRedrop);

        harness.Probe.Active.Add("mic-old");
        for (var cycle = 0; cycle < 6; cycle++)
        {
            var fresh = harness.Factory.Add("mic-old");
            await WaitUntil(() => harness.MicSource.Started && ReferenceEquals(harness.MicSource.Recorder, fresh));
            fresh.Drop(new AudioDeviceDisconnectedException(unchecked((int)0x88890004)));
        }

        // Disconnect lines: the first drop and rapid re-drops 1-3, then one summary and silence.
        var disconnects = harness.Issues.Where(issue => issue.Message.Contains("disconnected (", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, disconnects.Count);
        var summary = Assert.Single(harness.Issues, issue => issue.Message.Contains("keeps disconnecting; retrying every", StringComparison.Ordinal));
        Assert.StartsWith("Microphone", summary.Message, StringComparison.Ordinal);
        Assert.Equal(5, harness.Issues.Count);

        // Reconnect lines stop once the run is flapping (6 reconnects, the last two after the 4th rapid re-drop).
        Assert.Equal(4, harness.Session.GetIssues().Count(line => line.Contains("(reconnect)", StringComparison.Ordinal)));

        // Every drop and reconnect is still in the metadata.
        var reasons = harness.Session.Metadata.DeviceChanges.Select(change => change.Reason).ToArray();
        Assert.Equal(7, reasons.Count(reason => reason == DeviceChangeReasons.Disconnect));
        Assert.Equal(6, reasons.Count(reason => reason == DeviceChangeReasons.Reconnect));
        Assert.True(harness.Session.GetDeviceStatus(RecordingSourceKind.Microphone)!.RapidRedrop);

        // Picking a device ends the run.
        var picked = await harness.Session.SwitchSourceAsync(
            RecordingSourceKind.Microphone, new AudioDeviceInfo("mic-new", "New mic"), DeviceChangeReasons.User, CancellationToken.None);
        Assert.True(picked.Succeeded);
        Assert.False(harness.Session.GetDeviceStatus(RecordingSourceKind.Microphone)!.RapidRedrop);
        await harness.StopAsync();
    }

    [Fact]
    public async Task ADeviceThatStaysUp_StartsAFreshRunOnItsNextDrop()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = SessionHarness.Create(
            temporary,
            rapidRedropWindow: TimeSpan.FromMilliseconds(50),
            stableUptime: TimeSpan.FromMilliseconds(150),
            maxReconnectInterval: TimeSpan.FromMilliseconds(320));
        harness.Session.Start();
        harness.Mic.Drop(new AudioDeviceDisconnectedException(unchecked((int)0x88890004)));
        harness.Probe.Active.Add("mic-old");
        var returned = harness.Factory.Add("mic-old");
        await WaitUntil(() => harness.MicSource.Started && ReferenceEquals(harness.MicSource.Recorder, returned));

        await Task.Delay(400); // longer than the stable uptime
        returned.Drop(new AudioDeviceDisconnectedException(unchecked((int)0x88890004)));

        Assert.False(harness.Session.GetDeviceStatus(RecordingSourceKind.Microphone)!.RapidRedrop);
        Assert.Equal(2, harness.Issues.Count(issue => issue.Message.Contains("disconnected (", StringComparison.Ordinal)));
        await harness.StopAsync();
    }

    [Fact]
    public void Failure_IsClassifiedAsDeviceInvalidated_ByTypeOrHresult()
    {
        Assert.True(CaptureFailure.IsDeviceInvalidated(new AudioDeviceDisconnectedException(unchecked((int)0x88890004))));
        Assert.True(CaptureFailure.IsDeviceInvalidated(new InvalidOperationException { HResult = unchecked((int)0x88890004) }));
        Assert.False(CaptureFailure.IsDeviceInvalidated(new InvalidOperationException("other")));
        Assert.False(CaptureFailure.IsDeviceInvalidated(null));
    }

    [Fact]
    public async Task ADroppedDevice_IsWarnedAboutNotErrored_AndRecordedInTheMetadata()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = SessionHarness.Create(temporary);
        harness.Session.Start();

        harness.Mic.Drop(new AudioDeviceDisconnectedException(unchecked((int)0x88890004)));

        var issue = Assert.Single(harness.Issues);
        Assert.Null(issue.Exception); // logged at Warning, not as an exception-bearing Error
        Assert.Contains("disconnected", issue.Message, StringComparison.Ordinal);
        Assert.True(harness.MicSource.Disconnected);
        var change = Assert.Single(harness.Session.Metadata.DeviceChanges);
        Assert.Equal(DeviceChangeReasons.Disconnect, change.Reason);
        Assert.Equal("mic-old", change.DeviceId);
        await harness.StopAsync();
    }

    [Fact]
    public async Task AnOtherwiseUnexplainedStop_IsStillReportedWithItsException()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = SessionHarness.Create(temporary);
        harness.Session.Start();
        var failure = new InvalidOperationException("driver fault");

        harness.Mic.Drop(failure);

        Assert.Same(failure, Assert.Single(harness.Issues).Exception);
        await harness.StopAsync();
    }

    [Fact]
    public async Task WhenTheOriginalDeviceReturns_CaptureGoesBackToItAutomatically()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = SessionHarness.Create(temporary);
        harness.Session.Start();
        harness.Mic.Drop(new AudioDeviceDisconnectedException(unchecked((int)0x88890004)));

        await Task.Delay(300);
        Assert.False(harness.MicSource.Started); // still gone: the probe says inactive
        Assert.Contains("mic-old", harness.Probe.Probed);

        harness.Probe.Active.Add("mic-old");
        harness.Factory.Add("mic-old"); // Windows hands out a fresh recorder for the returned endpoint
        var returned = harness.Factory.Recorder("mic-old");
        await WaitUntil(() => harness.MicSource.Started);

        Assert.False(harness.MicSource.Disconnected);
        Assert.True(returned.StartCalled);
        Assert.Equal(
            [DeviceChangeReasons.Disconnect, DeviceChangeReasons.Reconnect],
            harness.Session.Metadata.DeviceChanges.Select(change => change.Reason).ToArray());
        await harness.StopAsync();
    }

    [Fact]
    public async Task AfterAUserPick_TheDroppedDeviceReturningDoesNotTakeCaptureBack()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = SessionHarness.Create(temporary);
        harness.Factory.Add("mic-new");
        harness.Session.Start();
        harness.Mic.Drop(new AudioDeviceDisconnectedException(unchecked((int)0x88890004)));

        var picked = await harness.Session.SwitchSourceAsync(
            RecordingSourceKind.Microphone,
            new AudioDeviceInfo("mic-new", "New mic"),
            DeviceChangeReasons.User,
            CancellationToken.None);
        Assert.True(picked.Succeeded);

        harness.Probe.Active.Add("mic-old");
        harness.Factory.Add("mic-old");
        await Task.Delay(400);

        Assert.Equal("mic-new", harness.MicSource.DeviceId);
        Assert.DoesNotContain(harness.Session.Metadata.DeviceChanges, change => change.Reason == DeviceChangeReasons.Reconnect);
        await harness.StopAsync();
    }

    [Fact]
    public async Task PickingTheWorkingDeviceAgain_ChangesNothing()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = SessionHarness.Create(temporary);
        harness.Session.Start();
        var opensBefore = harness.Factory.Opened.Count;

        var result = await harness.Session.SwitchSourceAsync(
            RecordingSourceKind.Microphone,
            new AudioDeviceInfo("mic-old", "Old mic"),
            DeviceChangeReasons.User,
            CancellationToken.None);

        Assert.Equal(SwitchOutcome.AlreadyActive, result.Outcome);
        Assert.Equal(opensBefore, harness.Factory.Opened.Count);
        Assert.Equal(0, harness.Mic.StopCalls);
        Assert.Empty(harness.Session.Metadata.DeviceChanges);
        Assert.Empty(harness.Session.GetIssues());
        Assert.True(harness.MicSource.Started);
        await harness.StopAsync();
    }

    [Fact]
    public async Task AFailedUserPick_KeepsWaitingForTheOriginalDevice()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = SessionHarness.Create(temporary);
        harness.Factory.Unavailable.Add("mic-bad");
        harness.Session.Start();
        harness.Mic.Drop(new AudioDeviceDisconnectedException(unchecked((int)0x88890004)));

        var picked = await harness.Session.SwitchSourceAsync(
            RecordingSourceKind.Microphone,
            new AudioDeviceInfo("mic-bad", "Bad mic"),
            DeviceChangeReasons.User,
            CancellationToken.None);
        Assert.False(picked.Succeeded);

        harness.Probe.Active.Add("mic-old");
        harness.Factory.Add("mic-old");
        await WaitUntil(() => harness.MicSource.Started);

        Assert.Equal("mic-old", harness.MicSource.DeviceId);
        await harness.StopAsync();
    }

    [Fact]
    public async Task ProcessLoopbackComputerAudio_HasNothingToSwitchOrReconnect()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = SessionHarness.Create(temporary, processComputer: true);
        harness.Session.Start();

        harness.Computer!.Drop(new InvalidOperationException("app audio ended"));

        Assert.False(harness.ComputerSource!.SupportsSwitching);
        Assert.Empty(harness.Session.Metadata.DeviceChanges);
        Assert.Contains(harness.Issues, issue => issue.Message.Contains("Computer audio stopped unexpectedly", StringComparison.Ordinal));

        var result = await harness.Session.SwitchSourceAsync(
            RecordingSourceKind.ComputerAudio, new AudioDeviceInfo("out-1", "Speakers"), DeviceChangeReasons.User, CancellationToken.None);
        Assert.Equal(SwitchOutcome.NotSupported, result.Outcome);

        await Task.Delay(300);
        Assert.Empty(harness.Probe.Probed);
        await harness.StopAsync();
    }

    [Fact]
    public async Task OnceTheSessionIsStopping_AReturnedDeviceIsIgnored()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = SessionHarness.Create(temporary);
        harness.Session.Start();
        harness.Mic.Drop(new AudioDeviceDisconnectedException(unchecked((int)0x88890004)));
        var opensBeforeStop = harness.Factory.Opened.Count;

        await harness.StopAsync();
        harness.Probe.Active.Add("mic-old");
        harness.Factory.Add("mic-old");
        await Task.Delay(300);

        Assert.Equal(opensBeforeStop, harness.Factory.Opened.Count);
        Assert.False(harness.MicSource.Started);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the condition.");
            await Task.Delay(20);
        }
    }

    private sealed class SessionHarness : IAsyncDisposable
    {
        private bool stopped;

        public required CaptureSession Session { get; init; }

        public required FakeEndpointFactory Factory { get; init; }

        public required FakeEndpointProbe Probe { get; init; }

        public required CaptureSource MicSource { get; init; }

        public CaptureSource? ComputerSource { get; init; }

        public required FakeCaptureRecorder Mic { get; init; }

        public FakeCaptureRecorder? Computer { get; init; }

        public required List<(string Message, Exception? Exception)> Issues { get; init; }

        public static SessionHarness Create(
            TemporaryDirectory temporary,
            bool processComputer = false,
            TimeSpan? rapidRedropWindow = null,
            TimeSpan? stableUptime = null,
            TimeSpan? maxReconnectInterval = null,
            Action<string>? requestAutomaticStop = null,
            TimeSpan? maxDuration = null)
        {
            var factory = new FakeEndpointFactory();
            var probe = new FakeEndpointProbe();
            var mic = factory.Add("mic-old");
            var issues = new List<(string Message, Exception? Exception)>();
            CaptureSession? session = null;
            var sources = new List<CaptureSource>();

            var micSource = new CaptureSource(
                RecordingSourceKind.Microphone,
                "Microphone",
                mic,
                new RealtimeSourceWriter(mic.WaveFormat, Path.Combine(temporary.Path, "mic.wav")),
                factory.DeviceFor("mic-old"),
                "mic-old",
                "Old mic",
                factory,
                () => session!.IsStopping,
                (message, exception) => issues.Add((message, exception)),
                (source, exception) => session!.HandleSourceDropped(source, exception));
            sources.Add(micSource);

            CaptureSource? computerSource = null;
            FakeCaptureRecorder? computer = null;
            if (processComputer)
            {
                computer = new FakeCaptureRecorder(NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48_000, 2));
                computerSource = new CaptureSource(
                    RecordingSourceKind.ComputerAudio,
                    "Computer audio",
                    computer,
                    new RealtimeSourceWriter(computer.WaveFormat, Path.Combine(temporary.Path, "computer.wav")),
                    null,
                    null,
                    null,
                    null,
                    () => session!.IsStopping,
                    (message, exception) => issues.Add((message, exception)),
                    (source, exception) => session!.HandleSourceDropped(source, exception));
                sources.Add(computerSource);
            }

            var metadata = new RecordingMetadata
            {
                Id = "test",
                CreatedAt = DateTimeOffset.Now,
                Microphone = new MicrophoneMetadata { Enabled = true },
                ComputerAudio = new ComputerAudioMetadata(),
            };
            var request = new RecordingRequest(new AudioDeviceInfo("mic-old", "Old mic"), ComputerAudioMode.None, null, null);
            session = new CaptureSession(
                new RecordingPaths("test", temporary.Path),
                request,
                metadata,
                sources,
                NullLogger.Instance,
                (message, exception) => issues.Add((message, exception)),
                probe,
                reconnectProbeInterval: FastProbe,
                rapidRedropWindow: rapidRedropWindow,
                stableUptime: stableUptime,
                maxReconnectInterval: maxReconnectInterval,
                requestAutomaticStop: requestAutomaticStop,
                maxDuration: maxDuration);

            var harness = new SessionHarness
            {
                Session = session,
                Factory = factory,
                Probe = probe,
                MicSource = micSource,
                ComputerSource = computerSource,
                Mic = mic,
                Computer = computer,
                Issues = issues,
            };
            return harness;
        }

        public async Task StopAsync()
        {
            if (stopped)
            {
                return;
            }

            stopped = true;
            await Session.StopAndFinalizeSourcesAsync(CancellationToken.None);
        }

        public async ValueTask DisposeAsync()
        {
            if (!stopped)
            {
                await Session.AbortAsync();
            }

            Session.Dispose();
        }
    }
}
