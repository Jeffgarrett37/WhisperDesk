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

        public static SessionHarness Create(TemporaryDirectory temporary, bool processComputer = false)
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
                reconnectProbeInterval: FastProbe);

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
