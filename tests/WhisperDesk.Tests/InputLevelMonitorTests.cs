using System.Runtime.InteropServices;
using NAudio.Wave;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Audio.Monitoring;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Tests;

public sealed class AudioLevelTests
{
    [Theory]
    [InlineData(1f, 0.0)]
    [InlineData(0.1f, -20.0)]
    [InlineData(0.5f, -6.0206)]
    [InlineData(0.001f, -60.0)]
    [InlineData(0.0001f, -60.0)]
    [InlineData(0f, -60.0)]
    [InlineData(-0.5f, -60.0)]
    [InlineData(float.NaN, -60.0)]
    public void ToDecibels_IsTwentyLogTenOfThePeak_FlooredAtMinusSixty(float peak, double expected)
    {
        Assert.Equal(expected, AudioLevel.ToDecibels(peak), 3);
    }

    [Theory]
    [InlineData(1f, 1.0)]
    [InlineData(0.1f, 2.0 / 3.0)]
    [InlineData(0f, 0.0)]
    [InlineData(2f, 1.0)]
    public void ToFraction_MapsMinusSixtyToZeroDbOntoZeroToOne(float peak, double expected)
    {
        Assert.Equal(expected, AudioLevel.ToFraction(peak), 3);
    }

    [Theory]
    [InlineData(0.125f, "−18")]
    [InlineData(1f, "0")]
    [InlineData(0.5f, "−6")]
    [InlineData(0f, "−∞")]
    [InlineData(0.0005f, "−∞")]
    public void FormatDecibels_UsesARealMinusAndInfinityForSilence(float peak, string expected)
    {
        Assert.Equal(expected, AudioLevel.FormatDecibels(peak));
    }

    [Fact]
    public void PeakOf_ReadsFloatPackets()
    {
        var samples = new[] { 0.1f, -0.6f, 0.25f, 0f };
        var peak = AudioLevel.PeakOf(MemoryMarshal.AsBytes(samples.AsSpan()), WaveFormat.CreateIeeeFloatWaveFormat(48_000, 2));

        Assert.Equal(0.6f, peak, 4);
    }

    [Fact]
    public void PeakOf_ClampsAndIgnoresNaN()
    {
        var samples = new[] { float.NaN, 3f, 0.2f };
        var peak = AudioLevel.PeakOf(MemoryMarshal.AsBytes(samples.AsSpan()), WaveFormat.CreateIeeeFloatWaveFormat(48_000, 1));

        Assert.Equal(1f, peak);
    }

    [Fact]
    public void PeakOf_ReadsPcm16()
    {
        var samples = new short[] { 1000, -16384, 200 };
        var peak = AudioLevel.PeakOf(MemoryMarshal.AsBytes(samples.AsSpan()), new WaveFormat(48_000, 16, 1));

        Assert.Equal(0.5f, peak, 4);
    }

    [Fact]
    public void PeakOf_ReadsPcm24WithSignExtension()
    {
        // -4194304 (0xC00000) is -0.5 of full scale in 24-bit PCM.
        byte[] data = [0x01, 0x00, 0x00, 0x00, 0x00, 0xC0, 0x10, 0x00, 0x00];
        var peak = AudioLevel.PeakOf(data, new WaveFormat(48_000, 24, 1));

        Assert.Equal(0.5f, peak, 4);
    }

    [Fact]
    public void PeakOf_ReadsPcm32()
    {
        var samples = new[] { int.MinValue / 4, 100 };
        var peak = AudioLevel.PeakOf(MemoryMarshal.AsBytes(samples.AsSpan()), new WaveFormat(48_000, 32, 1));

        Assert.Equal(0.25f, peak, 4);
    }

    [Fact]
    public void PeakOf_IgnoresATrailingPartialSample()
    {
        byte[] data = [0x00, 0x00, 0x00, 0x3F, 0xFF, 0xFF];
        var peak = AudioLevel.PeakOf(data, WaveFormat.CreateIeeeFloatWaveFormat(48_000, 1));

        Assert.Equal(0.5f, peak, 4);
    }

    [Fact]
    public void PeakOf_UnsupportedFormatReadsAsSilence()
    {
        var format = new WaveFormat(8_000, 8, 1);

        Assert.False(AudioLevel.IsSupported(format));
        Assert.Equal(0f, AudioLevel.PeakOf([1, 2, 3], format));
    }
}

public sealed class DecayingPeakTests
{
    [Fact]
    public void Rises_Instantly_AndHalvesEveryHalfLife()
    {
        var clock = new ManualTimeProvider();
        var peak = new DecayingPeak(clock, TimeSpan.FromMilliseconds(200));

        peak.Offer(0.8f);
        Assert.Equal(0.8f, peak.Current, 4);

        clock.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(0.4f, peak.Current, 4);

        clock.Advance(TimeSpan.FromMilliseconds(400));
        Assert.Equal(0.1f, peak.Current, 4);
    }

    [Fact]
    public void ALouderOfferWins_AQuieterOneDoesNotLowerTheReading()
    {
        var clock = new ManualTimeProvider();
        var peak = new DecayingPeak(clock, TimeSpan.FromMilliseconds(200));

        peak.Offer(0.5f);
        peak.Offer(0.1f);
        Assert.Equal(0.5f, peak.Current, 4);

        peak.Offer(0.9f);
        Assert.Equal(0.9f, peak.Current, 4);
    }

    [Fact]
    public void DecaysToExactlyZero_AndIgnoresSilenceOffers()
    {
        var clock = new ManualTimeProvider();
        var peak = new DecayingPeak(clock, TimeSpan.FromMilliseconds(100));

        peak.Offer(0f);
        Assert.Equal(0f, peak.Current);

        peak.Offer(0.5f);
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(0f, peak.Current);
    }
}

public sealed class InputLevelMonitorTests
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(30);

    private static byte[] FloatPacket(float value)
    {
        var samples = new[] { value, value };
        return MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();
    }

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

    private static InputLevelMonitor Create(
        FakeEndpointFactory endpoints,
        FakeProcessLoopbackFactory? processes = null,
        ListLogger<InputLevelMonitor>? logger = null,
        TimeProvider? clock = null) =>
        new(logger ?? new ListLogger<InputLevelMonitor>(), endpoints, processes ?? new FakeProcessLoopbackFactory(), Debounce, clock);

    [Fact]
    public async Task OpensTheMicrophoneAndSystemLoopback_AndReadsTheirLevels()
    {
        var endpoints = new FakeEndpointFactory();
        var mic = endpoints.Add("mic-1");
        var output = endpoints.Add("out-1");
        await using var monitor = Create(endpoints);

        monitor.SetTarget(new InputMonitorTarget("mic-1", ComputerAudioMode.System, "out-1", null));
        await WaitUntilAsync(() => monitor.Levels is { MicrophoneState: InputMeterState.Live, ComputerState: InputMeterState.Live }, "both meters live");

        Assert.True(mic.StartCalled);
        Assert.True(output.StartCalled);
        Assert.Contains((RecordingSourceKind.Microphone, "mic-1"), endpoints.Opened);
        Assert.Contains((RecordingSourceKind.ComputerAudio, "out-1"), endpoints.Opened);

        mic.Push(FloatPacket(0.5f));
        output.Push(FloatPacket(0.25f));
        var levels = monitor.Levels;
        Assert.InRange(levels.Microphone, 0.4f, 0.5f);
        Assert.InRange(levels.Computer, 0.2f, 0.25f);
        Assert.True(monitor.IsRunning);
    }

    [Fact]
    public async Task ProcessMode_OpensProcessLoopback_NotTheEndpointFactory()
    {
        var endpoints = new FakeEndpointFactory();
        var processes = new FakeProcessLoopbackFactory();
        var app = processes.Add(4321);
        await using var monitor = Create(endpoints, processes);

        monitor.SetTarget(new InputMonitorTarget(null, ComputerAudioMode.Process, null, 4321));
        await WaitUntilAsync(() => monitor.Levels.ComputerState == InputMeterState.Live, "process meter live");

        Assert.Equal([4321], processes.Opened);
        Assert.Empty(endpoints.Opened);
        Assert.True(app.StartCalled);
        Assert.Equal(InputMeterState.Off, monitor.Levels.MicrophoneState);
    }

    [Fact]
    public async Task RapidTargetChanges_OpenOnlyTheFinalTarget()
    {
        var endpoints = new FakeEndpointFactory();
        endpoints.Add("mic-a");
        endpoints.Add("mic-b");
        endpoints.Add("mic-c");
        await using var monitor = Create(endpoints);

        monitor.SetTarget(new InputMonitorTarget("mic-a", ComputerAudioMode.None, null, null));
        monitor.SetTarget(new InputMonitorTarget("mic-b", ComputerAudioMode.None, null, null));
        monitor.SetTarget(new InputMonitorTarget("mic-c", ComputerAudioMode.None, null, null));
        await WaitUntilAsync(() => monitor.Levels.MicrophoneState == InputMeterState.Live, "final meter live");
        await Task.Delay(Debounce * 3);

        Assert.Equal([(RecordingSourceKind.Microphone, "mic-c")], endpoints.Opened);
    }

    [Fact]
    public async Task ChangingTheTarget_ClosesTheOldCaptureBeforeOpeningTheNext()
    {
        var endpoints = new FakeEndpointFactory();
        var first = endpoints.Add("mic-a");
        var second = endpoints.Add("mic-b");
        await using var monitor = Create(endpoints);

        monitor.SetTarget(new InputMonitorTarget("mic-a", ComputerAudioMode.None, null, null));
        await WaitUntilAsync(() => first.StartCalled, "first capture started");
        var firstDisposedWhenSecondOpened = false;
        endpoints.OnOpen = id => firstDisposedWhenSecondOpened |= id == "mic-b" && first.Disposed;

        monitor.SetTarget(new InputMonitorTarget("mic-b", ComputerAudioMode.None, null, null));
        await WaitUntilAsync(() => second.StartCalled, "second capture started");

        Assert.True(firstDisposedWhenSecondOpened);
        Assert.True(endpoints.DeviceFor("mic-a").Disposed);
    }

    [Fact]
    public async Task StopAsync_ClosesEveryCaptureAndItsDevice_BeforeItReturns()
    {
        var endpoints = new FakeEndpointFactory();
        var mic = endpoints.Add("mic-1");
        var output = endpoints.Add("out-1");
        await using var monitor = Create(endpoints);
        monitor.SetTarget(new InputMonitorTarget("mic-1", ComputerAudioMode.System, "out-1", null));
        await WaitUntilAsync(() => monitor.Levels.ComputerState == InputMeterState.Live, "meters live");

        await monitor.StopAsync();

        Assert.True(mic.Disposed);
        Assert.True(output.Disposed);
        Assert.True(endpoints.DeviceFor("mic-1").Disposed);
        Assert.True(endpoints.DeviceFor("out-1").Disposed);
        Assert.True(mic.StopCalls >= 1);
        Assert.False(monitor.IsRunning);
        Assert.Equal(InputLevels.Silent, monitor.Levels);
    }

    [Fact]
    public async Task StopAsync_DuringTheDebounce_MeansTheTargetNeverOpens()
    {
        var endpoints = new FakeEndpointFactory();
        endpoints.Add("mic-1");
        await using var monitor = Create(endpoints);

        monitor.SetTarget(new InputMonitorTarget("mic-1", ComputerAudioMode.None, null, null));
        await monitor.StopAsync();
        await Task.Delay(Debounce * 4);

        Assert.Empty(endpoints.Opened);
        Assert.False(monitor.IsRunning);
    }

    [Fact]
    public async Task NullTarget_StopsTheCaptures()
    {
        var endpoints = new FakeEndpointFactory();
        var mic = endpoints.Add("mic-1");
        await using var monitor = Create(endpoints);
        monitor.SetTarget(new InputMonitorTarget("mic-1", ComputerAudioMode.None, null, null));
        await WaitUntilAsync(() => mic.StartCalled, "capture started");

        monitor.SetTarget(null);
        await WaitUntilAsync(() => mic.Disposed, "capture closed");

        Assert.Equal(InputMeterState.Off, monitor.Levels.MicrophoneState);
    }

    [Fact]
    public async Task ADeviceThatCannotBeOpened_ShowsADash_AndIsLoggedOnce()
    {
        var endpoints = new FakeEndpointFactory();
        endpoints.Unavailable.Add("mic-bad");
        var logger = new ListLogger<InputLevelMonitor>();
        await using var monitor = Create(endpoints, logger: logger);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            monitor.SetTarget(new InputMonitorTarget("mic-bad", ComputerAudioMode.None, null, null));
            await WaitUntilAsync(() => monitor.Levels.MicrophoneState == InputMeterState.Unavailable, "dash meter");
            monitor.SetTarget(null);
            await monitor.StopAsync();
        }

        Assert.Equal(1, logger.Entries.Count(entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning && entry.Message.Contains("mic-bad", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task OneSourceFailing_DoesNotStopTheOther()
    {
        var endpoints = new FakeEndpointFactory();
        endpoints.Add("mic-1");
        await using var monitor = Create(endpoints);

        monitor.SetTarget(new InputMonitorTarget("mic-1", ComputerAudioMode.System, "out-missing", null));
        await WaitUntilAsync(() => monitor.Levels.ComputerState == InputMeterState.Unavailable, "computer dash");

        Assert.Equal(InputMeterState.Live, monitor.Levels.MicrophoneState);
    }

    [Fact]
    public async Task AnUnmeterableFormat_IsAnUnavailableMeter_AndTheDeviceIsReleased()
    {
        var endpoints = new FakeEndpointFactory();
        var odd = endpoints.Add("mic-odd", new WaveFormat(8_000, 8, 1));
        await using var monitor = Create(endpoints);

        monitor.SetTarget(new InputMonitorTarget("mic-odd", ComputerAudioMode.None, null, null));
        await WaitUntilAsync(() => monitor.Levels.MicrophoneState == InputMeterState.Unavailable, "dash meter");

        Assert.True(odd.Disposed);
        Assert.False(odd.StartCalled);
    }

    [Fact]
    public async Task ACaptureThatDropsByItself_BecomesADash()
    {
        var endpoints = new FakeEndpointFactory();
        var mic = endpoints.Add("mic-1");
        await using var monitor = Create(endpoints);
        monitor.SetTarget(new InputMonitorTarget("mic-1", ComputerAudioMode.None, null, null));
        await WaitUntilAsync(() => mic.StartCalled, "capture started");

        mic.Drop(new InvalidOperationException("device removed"));

        Assert.Equal(InputMeterState.Unavailable, monitor.Levels.MicrophoneState);
    }

    [Fact]
    public async Task TheLevelFallsAwayWhenNoPacketsArrive()
    {
        var endpoints = new FakeEndpointFactory();
        var mic = endpoints.Add("mic-1");
        var clock = new ManualTimeProvider();
        await using var monitor = Create(endpoints, clock: clock);
        monitor.SetTarget(new InputMonitorTarget("mic-1", ComputerAudioMode.None, null, null));
        await WaitUntilAsync(() => mic.StartCalled, "capture started");

        mic.Push(FloatPacket(0.8f));
        Assert.True(monitor.Levels.Microphone > 0.7f);

        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(0f, monitor.Levels.Microphone);
    }
}

public sealed class AudioLevelExtensibleTests
{
    [Fact]
    public void ExtensibleFloatFormat_IsSupported_AndRead()
    {
        // WASAPI shared-mode loopback reports WAVE_FORMAT_EXTENSIBLE with a float sub-format.
        var format = new WaveFormatExtensible(48_000, 32, 2);
        var samples = new[] { 0.5f, -0.25f };

        Assert.True(AudioLevel.IsSupported(format));
        Assert.Equal(0.5f, AudioLevel.PeakOf(MemoryMarshal.AsBytes(samples.AsSpan()), format), 4);
    }
}
