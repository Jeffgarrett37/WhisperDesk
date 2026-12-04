using Microsoft.Extensions.Logging.Abstractions;
using NAudio.CoreAudioApi;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Tests;

public sealed class NoSourceAutoStopTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(400);
    private static readonly long DisconnectHresult = unchecked((int)0x88890004);

    [Fact]
    public void Watchdog_FiresOnceAfterFiveMinutesOfNoLiveSource()
    {
        var watchdog = new NoSourceWatchdog();
        Assert.Equal(TimeSpan.FromMinutes(5), watchdog.Timeout);

        Assert.False(watchdog.Update(anyLive: true, TimeSpan.FromMinutes(1)));
        Assert.Null(watchdog.Remaining(TimeSpan.FromMinutes(1)));

        Assert.False(watchdog.Update(anyLive: false, TimeSpan.FromMinutes(10)));
        Assert.Equal(TimeSpan.FromMinutes(5), watchdog.Remaining(TimeSpan.FromMinutes(10)));
        Assert.False(watchdog.Update(false, TimeSpan.FromMinutes(14) + TimeSpan.FromSeconds(59)));
        Assert.Equal(TimeSpan.FromSeconds(1), watchdog.Remaining(TimeSpan.FromMinutes(14) + TimeSpan.FromSeconds(59)));
        Assert.True(watchdog.Update(false, TimeSpan.FromMinutes(15)));
        Assert.False(watchdog.Update(false, TimeSpan.FromMinutes(16)), "must fire once, not on every tick");
        Assert.Equal(TimeSpan.Zero, watchdog.Remaining(TimeSpan.FromMinutes(16)));
    }

    [Fact]
    public void Watchdog_ResetsTheMomentAnySourceIsLiveAgain()
    {
        var watchdog = new NoSourceWatchdog();
        watchdog.Update(false, TimeSpan.FromMinutes(1));
        Assert.False(watchdog.Update(false, TimeSpan.FromMinutes(5)));

        watchdog.Update(anyLive: true, TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(30));
        Assert.Null(watchdog.Remaining(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(30)));

        // Dead again at 6:00: the five minutes start over from there, not from 1:00.
        Assert.False(watchdog.Update(false, TimeSpan.FromMinutes(6)));
        Assert.False(watchdog.Update(false, TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(59)));
        Assert.True(watchdog.Update(false, TimeSpan.FromMinutes(11)));
    }

    [Fact]
    public void Countdown_IsFormattedAsMinutesAndSeconds()
    {
        Assert.Equal("4:12", WhisperDesk.App.ViewModels.RecordingAlerts.FormatCountdown(TimeSpan.FromSeconds(251.2)));
        Assert.Equal("5:00", WhisperDesk.App.ViewModels.RecordingAlerts.FormatCountdown(TimeSpan.FromMinutes(5)));
        Assert.Equal("0:00", WhisperDesk.App.ViewModels.RecordingAlerts.FormatCountdown(TimeSpan.Zero));
    }

    [Fact]
    public async Task RecordingWithNoLiveSource_StopsItselfThroughTheNormalPath()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = ServiceHarness.Create(temporary);
        await harness.StartAsync();

        harness.Mic.Drop(new AudioDeviceDisconnectedException((int)DisconnectHresult));
        await WaitUntil(() => harness.Service.Progress.AutoStopRemaining is not null);
        Assert.True(harness.Service.Progress.MicrophoneDevice!.Disconnected);

        await WaitUntil(() => harness.Service.Progress.State == RecordingState.Completed);

        var recording = harness.Service.LastRecording;
        Assert.NotNull(recording);
        Assert.True(File.Exists(Path.Combine(recording.DirectoryPath, "mix.wav")), "mix.wav was not built by the automatic stop");
        Assert.Contains(RecordingService.NoSourceStopIssue, recording.Metadata.Errors);
        Assert.Equal("Stopped automatically: no audio source for 5 minutes.", RecordingService.NoSourceStopIssue);
        Assert.Contains(recording.Metadata.DeviceChanges, change => change.Reason == DeviceChangeReasons.Disconnect);
        Assert.Equal(RecordingState.Completed, recording.Metadata.State);

        var saved = await harness.Storage.TryLoadMetadataAsync(Path.Combine(recording.DirectoryPath, "recording.json"));
        Assert.Contains(RecordingService.NoSourceStopIssue, saved!.Errors);
    }

    [Fact]
    public async Task PickingADeviceBeforeTheTimeout_KeepsTheRecordingGoing_AndTheCountdownResets()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = ServiceHarness.Create(temporary);
        harness.Factory.Add("mic-new");
        await harness.StartAsync();
        harness.Mic.Drop(new AudioDeviceDisconnectedException((int)DisconnectHresult));
        await Task.Delay(150);

        var result = await harness.Service.SwitchSourceDeviceAsync(
            RecordingSourceKind.Microphone, new AudioDeviceInfo("mic-new", "New mic"));
        Assert.True(result.Succeeded, result.Error);
        await WaitUntil(() => harness.Service.Progress.AutoStopRemaining is null);

        await Task.Delay(Short + TimeSpan.FromMilliseconds(300));
        Assert.Equal(RecordingState.Recording, harness.Service.Progress.State);
        Assert.Equal("New mic", harness.Service.Progress.MicrophoneDevice!.DeviceName);

        var stopped = await harness.Service.StopAsync();
        Assert.NotNull(stopped);
        Assert.DoesNotContain(RecordingService.NoSourceStopIssue, stopped.Metadata.Errors);
        Assert.Equal(
            [DeviceChangeReasons.Disconnect, DeviceChangeReasons.User],
            stopped.Metadata.DeviceChanges.Select(change => change.Reason).ToArray());
        Assert.Equal("mic-new", stopped.Metadata.DeviceChanges[1].DeviceId);

        // The started-with device stays in the original metadata block.
        Assert.Equal("mic-old", stopped.Metadata.Microphone.DeviceId);
    }

    [Fact]
    public async Task ADeviceSwitchWhileRecording_IsNeverReportedAsAnUnexpectedStop()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = ServiceHarness.Create(temporary);
        harness.Factory.Add("mic-new");
        await harness.StartAsync();

        var result = await harness.Service.SwitchSourceDeviceAsync(
            RecordingSourceKind.Microphone, new AudioDeviceInfo("mic-new", "New mic"));
        Assert.True(result.Succeeded, result.Error);

        var stopped = await harness.Service.StopAsync();
        Assert.NotNull(stopped);
        Assert.DoesNotContain(stopped.Metadata.Errors, error => error.Contains("stopped unexpectedly", StringComparison.Ordinal));
        Assert.Contains(stopped.Metadata.Errors, error => error.Contains("switched to New mic", StringComparison.Ordinal));
        Assert.Single(stopped.Metadata.DeviceChanges);
    }

    [Fact]
    public async Task SwitchingOutsideARecording_IsRefused()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = ServiceHarness.Create(temporary);

        var result = await harness.Service.SwitchSourceDeviceAsync(
            RecordingSourceKind.Microphone, new AudioDeviceInfo("mic-old", "Old mic"));

        Assert.False(result.Succeeded);
        Assert.Contains("while recording", result.Error, StringComparison.Ordinal);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the condition.");
            await Task.Delay(20);
        }
    }

    private sealed class ServiceHarness : IAsyncDisposable
    {
        public required RecordingService Service { get; init; }

        public required FakeEndpointFactory Factory { get; init; }

        public required FakeCaptureRecorder Mic { get; init; }

        public required RecordingStorage Storage { get; init; }

        public static ServiceHarness Create(TemporaryDirectory temporary)
        {
            var factory = new FakeEndpointFactory();
            var mic = factory.Add("mic-old");
            var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
            var service = new RecordingService(
                storage,
                new RecordingStateMachine(),
                NullLogger<RecordingService>.Instance,
                factory,
                new FakeEndpointProbe(),
                noSourceTimeout: Short);
            return new ServiceHarness { Service = service, Factory = factory, Mic = mic, Storage = storage };
        }

        public Task StartAsync() => Service.StartAsync(new RecordingRequest(
            new AudioDeviceInfo("mic-old", "Old mic"), ComputerAudioMode.None, null, null));

        public ValueTask DisposeAsync() => Service.DisposeAsync();
    }
}
