using System.Diagnostics;
using NAudio.Wave;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class NonParallelCaptureTimingGroup
{
    public const string Name = "Capture timing (non-parallel)";
}

/// <summary>
/// These tests drain a wall-clock-paced mixer from a test-driven pump, so CPU contention from other test
/// classes would starve the pump and shift where audio lands. They run alone, and they wait for outcomes
/// (and measure positions from <see cref="RealtimeSourceWriter.FramesWritten"/>) rather than assume timing.
/// </summary>
[Collection(NonParallelCaptureTimingGroup.Name)]
public sealed class CaptureSourceSwitchTests
{
    private static readonly TimeSpan OutcomeTimeout = TimeSpan.FromSeconds(10);

    private static readonly WaveFormat Stereo48 = WaveFormat.CreateIeeeFloatWaveFormat(48_000, 2);

    [Fact]
    public async Task Rebind_FromStereo48kToQuad44k_KeepsTheTimelineMonotonicAndTheOutputStereo48k()
    {
        using var temporary = new TemporaryDirectory();
        var file = Path.Combine(temporary.Path, "mic.wav");
        using var writer = new RealtimeSourceWriter(Stereo48, file);
        var clock = new Stopwatch();
        writer.Start();
        clock.Start();
        await PumpUntil(writer, clock, () => writer.FramesWritten > 0, "the writer to produce its first frames");

        // Every position below is in frames of the written file, taken from what the writer has actually
        // written, so a pump that fell behind the wall clock moves the windows with it.
        var firstToneStart = writer.FramesWritten;
        writer.AddSamples(FloatTone(48_000, 2, seconds: 0.4, amplitude: 0.5f));
        await PumpUntil(writer, clock, () => writer.FramesWritten >= firstToneStart + Frames(0.9), "the first tone and the old endpoint's silence to be written");
        var beforeGap = writer.FramesWritten;
        Assert.True(beforeGap > 0);

        // The old endpoint goes quiet for a while, then the new one (44.1 kHz, four channels) takes over.
        writer.Rebind(WaveFormat.CreateIeeeFloatWaveFormat(44_100, 4));
        Assert.Equal(2, writer.MixerInputFormat.Channels);
        Assert.Equal(44_100, writer.MixerInputFormat.SampleRate);
        await PumpUntil(writer, clock, () => writer.FramesWritten >= beforeGap + Frames(0.5), "the gap after the rebind to be written");
        var duringGap = writer.FramesWritten;
        Assert.True(duringGap >= beforeGap, "FramesWritten went backwards across the gap");

        var secondToneStart = writer.FramesWritten;
        writer.AddSamples(FloatTone(44_100, 4, seconds: 0.4, amplitude: 0.5f));
        await PumpUntil(writer, clock, () => writer.FramesWritten >= secondToneStart + Frames(0.7), "the new endpoint's tone to be written");
        Assert.True(writer.FramesWritten >= duringGap, "FramesWritten went backwards after the rebind");

        var target = FramesAt(clock, 0);
        writer.CompleteTo(target);
        Assert.Equal(target, writer.FramesWritten);
        writer.Dispose();

        using var reader = new WaveFileReader(file);
        Assert.Equal(48_000, reader.WaveFormat.SampleRate);
        Assert.Equal(2, reader.WaveFormat.Channels);
        Assert.Equal(WaveFormatEncoding.IeeeFloat, reader.WaveFormat.Encoding);
        Assert.Equal(target, reader.SampleCount);

        // Margins of 100 ms cover the mixer's 50 ms latency and the resampler's edges. The old tone is
        // 0.4 s long from firstToneStart, so by +0.5 s it is over; the new one cannot start before it
        // was added.
        var samples = ReadAll(file);
        var firstTone = RmsFrames(samples, firstToneStart + Frames(0.1), firstToneStart + Frames(0.3));
        var gap = RmsFrames(samples, firstToneStart + Frames(0.5), secondToneStart - Frames(0.1));
        var secondTone = RmsFrames(samples, secondToneStart + Frames(0.1), secondToneStart + Frames(0.3));
        Assert.True(firstTone > 0.2, $"first endpoint's audio missing (rms {firstTone})");
        Assert.True(gap < 0.001, $"the gap was not silent (rms {gap})");
        Assert.True(secondTone > 0.2, $"new endpoint's audio missing (rms {secondTone})");
    }

    [Fact]
    public async Task ManySequentialRebinds_NeverAccumulateMixerInputs_AndKeepTheTimelineIntact()
    {
        // The mixer throws at 1024 inputs, so a retired endpoint's input must leave it.
        using var temporary = new TemporaryDirectory();
        var file = Path.Combine(temporary.Path, "mic.wav");
        using var writer = new RealtimeSourceWriter(Stereo48, file);
        var clock = new Stopwatch();
        writer.Start();
        clock.Start();
        Assert.Equal(2, writer.MixerInputCount); // the timeline anchor and the first endpoint

        var formats = new[]
        {
            WaveFormat.CreateIeeeFloatWaveFormat(44_100, 2),
            WaveFormat.CreateIeeeFloatWaveFormat(16_000, 1),
            WaveFormat.CreateIeeeFloatWaveFormat(48_000, 4),
        };
        var previousFrames = 0L;
        var highestCount = 0;
        for (var index = 0; index < 1_500; index++)
        {
            writer.Rebind(formats[index % formats.Length]);
            writer.DrainUpTo(FramesAt(clock, 0));
            highestCount = Math.Max(highestCount, writer.MixerInputCount);
            Assert.True(writer.FramesWritten >= previousFrames, "FramesWritten went backwards");
            previousFrames = writer.FramesWritten;
        }

        Assert.True(highestCount <= 4, $"mixer inputs accumulated: {highestCount}");
        Assert.Equal(2, writer.MixerInputCount); // the timeline anchor and the current endpoint

        // The surviving endpoint still delivers, and the output is still the 48 kHz stereo timeline.
        writer.AddSamples(FloatTone(48_000, 4, seconds: 0.4, amplitude: 0.5f));
        var toneStart = writer.FramesWritten;
        await PumpUntil(writer, clock, () => writer.FramesWritten >= toneStart + Frames(0.7), "the surviving endpoint's tone to be written");
        var target = FramesAt(clock, 0);
        writer.CompleteTo(target);
        writer.Dispose();

        using var reader = new WaveFileReader(file);
        Assert.Equal(48_000, reader.WaveFormat.SampleRate);
        Assert.Equal(2, reader.WaveFormat.Channels);
        Assert.Equal(target, reader.SampleCount);
        var tone = RmsFrames(ReadAll(file), toneStart + Frames(0.1), toneStart + Frames(0.3));
        Assert.True(tone > 0.2, $"audio after the rebinds is missing (rms {tone})");
    }

    [Fact]
    public void NAudioMixer_AddsTheTapResult_NotTheInputProvider_ToItsOutput()
    {
        // Pins the NAudio 3.1.0 contract RealtimeSourceWriter relies on to retire an input: Output is
        // the MixingSampleProvider, and the object AddInput put in it is whatever the tap returned.
        var mixer = new NAudio.Extras.RealtimeCaptureMixer(WaveFormat.CreateIeeeFloatWaveFormat(48_000, 2));
        var output = Assert.IsType<NAudio.Wave.SampleProviders.MixingSampleProvider>(mixer.Output);
        PeakTrackingSampleProvider? tapped = null;
        var input = mixer.AddInput(Stereo48, provider => tapped = new PeakTrackingSampleProvider(provider), TimeSpan.FromSeconds(1));

        Assert.NotNull(tapped);
        Assert.Contains(tapped, output.MixerInputs);
        Assert.DoesNotContain(input.SampleProvider, output.MixerInputs);

        output.RemoveMixerInput(tapped);
        Assert.Empty(output.MixerInputs);
    }

    [Fact]
    public async Task ARetiredInput_IsRemovedOnceItsBufferHasDrained_AndItsTailIsStillWritten()
    {
        using var temporary = new TemporaryDirectory();
        var file = Path.Combine(temporary.Path, "mic.wav");
        using var writer = new RealtimeSourceWriter(Stereo48, file);
        var clock = new Stopwatch();
        writer.Start();
        clock.Start();
        await PumpUntil(writer, clock, () => writer.FramesWritten >= Frames(0.1), "the writer to produce its first frames");

        // Buffer half a second on the first endpoint, then replace it while that audio is still queued.
        writer.AddSamples(FloatTone(48_000, 2, seconds: 0.5, amplitude: 0.5f));
        var toneStart = writer.FramesWritten;
        writer.Rebind(WaveFormat.CreateIeeeFloatWaveFormat(44_100, 2));
        Assert.Equal(3, writer.MixerInputCount); // anchor, new endpoint, and the old one draining

        await PumpUntil(writer, clock, () => writer.MixerInputCount == 2, "the drained retired input to be removed");
        await PumpUntil(writer, clock, () => writer.FramesWritten >= toneStart + Frames(0.7), "the queued tail to be written");
        Assert.Equal(2, writer.MixerInputCount);

        var target = FramesAt(clock, 0);
        writer.CompleteTo(target);
        writer.Dispose();
        var tail = RmsFrames(ReadAll(file), toneStart + Frames(0.1), toneStart + Frames(0.4));
        Assert.True(tail > 0.2, $"the retired endpoint's queued audio was lost (rms {tail})");
    }

    [Fact]
    public async Task ReboundToTheSameCaptureFormat_ReusesTheMixerInput()
    {
        using var temporary = new TemporaryDirectory();
        using var writer = new RealtimeSourceWriter(Stereo48, Path.Combine(temporary.Path, "mic.wav"));
        var clock = new Stopwatch();
        writer.Start();
        clock.Start();

        for (var index = 0; index < 50; index++)
        {
            writer.AddSamples(FloatTone(48_000, 2, seconds: 0.02, amplitude: 0.3f));
            writer.Rebind(Stereo48);
            Assert.Equal(2, writer.MixerInputCount);
        }

        await PumpUntil(writer, clock, () => writer.FramesWritten > 0, "the writer to produce frames");
        Assert.Equal(2, writer.MixerInputCount);
    }

    [Fact]
    public async Task ASourceMidSwitch_CountsAsLive_EvenThoughItIsNotStarted()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = Harness.Create(temporary, "old", "new");
        Assert.True(harness.Source.TryStart());
        Assert.True(harness.Source.IsLive);
        bool? startedMidSwitch = null;
        bool? liveMidSwitch = null;
        harness.Old.OnDispose = () =>
        {
            startedMidSwitch = harness.Source.Started;
            liveMidSwitch = harness.Source.IsLive;
        };

        var result = await harness.Source.SwitchToAsync("new", "New headset", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.False(startedMidSwitch); // the gap the countdown used to flash in
        Assert.True(liveMidSwitch);
        Assert.True(harness.Source.IsLive);

        // A failed start is not live afterwards.
        harness.Factory.Add("bad").ThrowOnStart = new InvalidOperationException("no");
        var failed = await harness.Source.SwitchToAsync("bad", "Bad", CancellationToken.None);
        Assert.Equal(SwitchOutcome.StartFailed, failed.Outcome);
        Assert.False(harness.Source.IsLive);
    }

    [Fact]
    public async Task SwitchingALiveSourceToItsOwnDevice_ReturnsWithoutTouchingTheRecorder()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = Harness.Create(temporary, "old", "new");
        Assert.True(harness.Source.TryStart());

        var result = await harness.Source.SwitchToAsync("OLD", "Old headset", CancellationToken.None);

        Assert.Equal(SwitchOutcome.AlreadyActive, result.Outcome);
        Assert.True(result.Succeeded);
        Assert.Empty(harness.Factory.Opened);
        Assert.Equal(0, harness.Old.StopCalls);
        Assert.False(harness.Old.Disposed);
        Assert.Same(harness.Old, harness.Source.Recorder);
        Assert.True(harness.Source.Started);
        Assert.False(harness.Source.Disconnected);
    }

    [Fact]
    public async Task SwitchingADroppedSourceToItsOwnDevice_StillReopensIt()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = Harness.Create(temporary, "old", "new");
        Assert.True(harness.Source.TryStart());
        harness.Old.Drop(new InvalidOperationException("gone"));
        Assert.True(harness.Source.Disconnected);
        var returned = harness.Factory.Add("old");

        var result = await harness.Source.SwitchToAsync("old", "Old headset", CancellationToken.None);

        Assert.Equal(SwitchOutcome.Switched, result.Outcome);
        Assert.Same(returned, harness.Source.Recorder);
        Assert.False(harness.Source.Disconnected);
    }

    [Fact]
    public async Task UserSwitch_IsNotReportedAsAnUnexpectedStop_AndRebindsToTheNewEndpoint()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = Harness.Create(temporary, "old", "new");
        Assert.True(harness.Source.TryStart());

        var result = await harness.Source.SwitchToAsync("new", "New headset", CancellationToken.None);

        Assert.Equal(SwitchOutcome.Switched, result.Outcome);
        Assert.Equal("new", harness.Source.DeviceId);
        Assert.Equal("New headset", harness.Source.FriendlyName);
        Assert.Empty(harness.Dropped);
        Assert.Empty(harness.Reported);
        Assert.False(harness.Source.Disconnected);
        Assert.True(harness.Source.Started);
        Assert.Equal(1, harness.Old.StopCalls);
        Assert.True(harness.Old.Disposed);
        Assert.True(harness.Factory.DeviceFor("old").Disposed);
        Assert.True(harness.New.StartCalled);

        // The old recorder no longer reaches the writer; the new one does.
        harness.Old.Push(FloatTone(48_000, 2, 0.1, 0.5f));
        Assert.Equal(0f, harness.Source.Writer.Level);
        harness.New.Push(FloatTone(48_000, 2, 0.1, 0.5f));
        var clock = Stopwatch.StartNew();
        var maxLevel = 0f;
        await PumpUntil(
            harness.Source.Writer,
            clock,
            () =>
            {
                maxLevel = Math.Max(maxLevel, harness.Source.Writer.Level);
                return maxLevel > 0f;
            },
            "the new endpoint's level to appear");
        Assert.True(maxLevel > 0f);
    }

    [Fact]
    public async Task SwitchingToTheCurrentDevice_RestartsItWithoutReportingADrop()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = Harness.Create(temporary, "old");
        harness.Factory.Add("old"); // a fresh recorder for the same endpoint id
        Assert.True(harness.Source.TryStart());

        var result = await harness.Source.SwitchToAsync("old", "Old", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Empty(harness.Dropped);
    }

    [Fact]
    public async Task SwitchToAnUnopenableDevice_LeavesTheCurrentEndpointRecording()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = Harness.Create(temporary, "old");
        harness.Factory.Unavailable.Add("broken");
        Assert.True(harness.Source.TryStart());

        var result = await harness.Source.SwitchToAsync("broken", "Broken", CancellationToken.None);

        Assert.Equal(SwitchOutcome.OpenFailed, result.Outcome);
        Assert.Equal("old", harness.Source.DeviceId);
        Assert.True(harness.Source.Started);
        Assert.Equal(0, harness.Old.StopCalls);
        Assert.False(harness.Old.Disposed);
    }

    [Fact]
    public async Task SwitchWhoseNewDeviceFailsToStart_LeavesTheSourceStoppedAndDisconnected()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = Harness.Create(temporary, "old", "new");
        harness.New.ThrowOnStart = new InvalidOperationException("device busy");
        Assert.True(harness.Source.TryStart());

        var result = await harness.Source.SwitchToAsync("new", "New", CancellationToken.None);

        Assert.Equal(SwitchOutcome.StartFailed, result.Outcome);
        Assert.False(harness.Source.Started);
        Assert.True(harness.Source.Disconnected);
        Assert.Empty(harness.Dropped);

        // The picker stays usable: a later switch to a good device recovers the source.
        var good = harness.Factory.Add("good");
        var retry = await harness.Source.SwitchToAsync("good", "Good", CancellationToken.None);
        Assert.True(retry.Succeeded);
        Assert.True(harness.Source.Started);
        Assert.False(harness.Source.Disconnected);
        Assert.True(good.StartCalled);
    }

    [Fact]
    public async Task UnexpectedStop_IsReportedOnce_AndMarksTheSourceDisconnected()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = Harness.Create(temporary, "old");
        Assert.True(harness.Source.TryStart());

        harness.Old.Drop(new InvalidOperationException("device invalidated"));

        Assert.Single(harness.Dropped);
        Assert.False(harness.Source.Started);
        Assert.True(harness.Source.Disconnected);
    }

    [Fact]
    public async Task SessionStopping_IsNotReportedAsADrop_AndAbandonsASwitch()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = Harness.Create(temporary, "old", "new");
        Assert.True(harness.Source.TryStart());
        harness.Stopping = true;

        harness.Old.Drop();
        Assert.Empty(harness.Dropped);

        var result = await harness.Source.SwitchToAsync("new", "New", CancellationToken.None);
        Assert.Equal(SwitchOutcome.Abandoned, result.Outcome);
        Assert.Empty(harness.Factory.Opened);
    }

    [Fact]
    public async Task ASourceWithoutAFactory_CannotBeSwitched()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = Harness.Create(temporary, "app", withFactory: false);
        Assert.False(harness.Source.SupportsSwitching);

        var result = await harness.Source.SwitchToAsync("anything", "Anything", CancellationToken.None);

        Assert.Equal(SwitchOutcome.NotSupported, result.Outcome);
    }

    [Fact]
    public async Task StopAfterASwitch_StopsTheNewRecorder()
    {
        using var temporary = new TemporaryDirectory();
        await using var harness = Harness.Create(temporary, "old", "new");
        harness.Stopping = false;
        Assert.True(harness.Source.TryStart());
        await harness.Source.SwitchToAsync("new", "New", CancellationToken.None);
        harness.Stopping = true;

        await harness.Source.StopAsync(CancellationToken.None);

        Assert.Equal(1, harness.New.StopCalls);
        Assert.Equal(1, harness.Old.StopCalls);
    }

    [Fact]
    public async Task MetadataWithoutDeviceChanges_StillLoads_AndChangesRoundTrip()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        await File.WriteAllTextAsync(
            paths.MetadataFile,
            """
            {
              "id": "abc",
              "createdAt": "2026-11-01T10:00:00+00:00",
              "durationMs": 1000,
              "state": "Completed",
              "microphone": { "enabled": true, "deviceId": "mic-1", "friendlyName": "Mic" },
              "computerAudio": { "mode": "System" },
              "errors": []
            }
            """);

        var loaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);

        Assert.NotNull(loaded);
        Assert.Empty(loaded.DeviceChanges);

        loaded.DeviceChanges.Add(new DeviceChangeMetadata(
            DeviceChangeSources.Microphone, 12_345, "mic-2", "Headset", DeviceChangeReasons.User));
        await storage.SaveMetadataAsync(paths, loaded);
        var reloaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);

        Assert.NotNull(reloaded);
        var change = Assert.Single(reloaded.DeviceChanges);
        Assert.Equal("microphone", change.Source);
        Assert.Equal(12_345, change.OffsetMs);
        Assert.Equal("mic-2", change.DeviceId);
        Assert.Equal("user", change.Reason);
        Assert.Contains("\"deviceChanges\"", await File.ReadAllTextAsync(paths.MetadataFile), StringComparison.Ordinal);
    }

    /// <summary>
    /// Drains on the same 20 ms cadence until <paramref name="condition"/> holds (checked after each drain),
    /// failing with a clear message if it does not within <see cref="OutcomeTimeout"/>. Waits for the
    /// outcome itself, so a slow runner only makes the test slower, not wrong.
    /// </summary>
    private static async Task PumpUntil(RealtimeSourceWriter writer, Stopwatch clock, Func<bool> condition, string description)
    {
        var deadline = clock.Elapsed + OutcomeTimeout;
        while (true)
        {
            writer.DrainUpTo(FramesAt(clock, 0));
            if (condition())
            {
                return;
            }

            Assert.True(clock.Elapsed < deadline, $"Timed out after {OutcomeTimeout.TotalSeconds:0} s waiting for {description}.");
            await Task.Delay(20);
        }
    }

    private static long Frames(double seconds) => (long)(seconds * 48_000);

    private static long FramesAt(Stopwatch clock, int marginMs) =>
        Math.Max(0, (long)((clock.Elapsed.TotalSeconds - (marginMs / 1000d)) * 48_000));

    private static byte[] FloatTone(int sampleRate, int channels, double seconds, float amplitude)
    {
        var frames = (int)(sampleRate * seconds);
        var samples = new float[frames * channels];
        for (var frame = 0; frame < frames; frame++)
        {
            var value = (float)(Math.Sin(2 * Math.PI * 440 * frame / sampleRate) * amplitude);
            for (var channel = 0; channel < channels; channel++)
            {
                samples[(frame * channels) + channel] = value;
            }
        }

        var bytes = new byte[samples.Length * sizeof(float)];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static float[] ReadAll(string path)
    {
        using var reader = new AudioFileReader(path);
        var samples = new float[reader.Length / sizeof(float)];
        var read = 0;
        while (read < samples.Length)
        {
            var count = reader.Read(samples.AsSpan(read));
            if (count == 0)
            {
                break;
            }

            read += count;
        }

        return samples;
    }

    private static double RmsFrames(float[] samples, long fromFrame, long toFrame)
    {
        var start = (int)(fromFrame * 2);
        var end = (int)Math.Min(samples.Length, toFrame * 2);
        double sum = 0;
        for (var index = start; index < end; index++)
        {
            sum += samples[index] * samples[index];
        }

        return Math.Sqrt(sum / Math.Max(1, end - start));
    }

    private sealed class Harness : IAsyncDisposable
    {
        public required CaptureSource Source { get; init; }

        public required FakeEndpointFactory Factory { get; init; }

        public required FakeCaptureRecorder Old { get; init; }

        public FakeCaptureRecorder New => Factory.Recorder("new");

        public List<CaptureSource> Dropped { get; } = [];

        public List<string> Reported { get; } = [];

        public bool Stopping { get; set; }

        public static Harness Create(TemporaryDirectory temporary, string firstDevice, string? secondDevice = null, bool withFactory = true)
        {
            var factory = new FakeEndpointFactory();
            var old = factory.Add(firstDevice);
            if (secondDevice is not null)
            {
                factory.Add(secondDevice);
            }

            var writer = new RealtimeSourceWriter(Stereo48, Path.Combine(temporary.Path, "mic.wav"));
            writer.Start();
            Harness? created = null;
            var source = new CaptureSource(
                RecordingSourceKind.Microphone,
                "Microphone",
                old,
                writer,
                factory.DeviceFor(firstDevice),
                firstDevice,
                "Old headset",
                withFactory ? factory : null,
                () => created!.Stopping,
                (message, _) => created!.Reported.Add(message),
                (dropped, _) => created!.Dropped.Add(dropped));
            created = new Harness { Source = source, Factory = factory, Old = old };
            return created;
        }

        public async ValueTask DisposeAsync()
        {
            Source.Writer.Dispose();
            await Source.DisposeAsync();
        }
    }
}
