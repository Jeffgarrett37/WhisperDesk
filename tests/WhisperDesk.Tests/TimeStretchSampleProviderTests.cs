using Microsoft.Extensions.Logging.Abstractions;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using WhisperDesk.Audio.Playback;

namespace WhisperDesk.Tests;

public sealed class TimeStretchSampleProviderTests
{
    private const int SampleRate = 48_000;

    /// <summary>A two-channel buffer: a sine of <paramref name="frequency"/> Hz on the left, a different one on the right.</summary>
    private static float[] Sine(double seconds, double frequency)
    {
        var frames = (int)(seconds * SampleRate);
        var data = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            data[2 * i] = (float)(0.5 * Math.Sin(2 * Math.PI * frequency * i / SampleRate));
            data[(2 * i) + 1] = (float)(0.4 * Math.Sin(2 * Math.PI * (frequency * 1.5) * i / SampleRate));
        }

        return data;
    }

    private static TimeStretchSampleProvider Create(float[] data, double rate) =>
        new(new ArraySampleProvider(data, SampleRate, 2), rate);

    private static List<float> ReadAll(TimeStretchSampleProvider provider, int chunk = 4096)
    {
        var all = new List<float>();
        var buffer = new float[chunk];
        int read;
        while ((read = provider.Read(buffer)) > 0)
        {
            all.AddRange(buffer.AsSpan(0, read).ToArray());
        }

        return all;
    }

    /// <summary>Dominant frequency of the left channel, from its zero crossings.</summary>
    private static double EstimateFrequency(List<float> interleaved, int fromFrame, int toFrame)
    {
        var crossings = 0;
        for (var i = fromFrame + 1; i < toFrame; i++)
        {
            if (interleaved[2 * (i - 1)] < 0 && interleaved[2 * i] >= 0)
            {
                crossings++;
            }
        }

        return crossings / ((toFrame - fromFrame) / (double)SampleRate);
    }

    [Theory]
    [InlineData(0.75)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void OutputLength_IsInputLengthOverTheRate(double rate)
    {
        var input = Sine(6, 220);

        var output = ReadAll(Create(input, rate));

        var expected = input.Length / rate;
        Assert.InRange(output.Count / expected, 0.98, 1.02);
    }

    [Fact]
    public void RateOfOne_IsABitExactPassthrough()
    {
        var input = Sine(2, 330);

        var output = ReadAll(Create(input, 1.0), chunk: 1000);

        Assert.Equal(input.Length, output.Count);
        Assert.True(input.AsSpan().SequenceEqual(output.ToArray()));
    }

    [Theory]
    [InlineData(0.75)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void Pitch_IsPreserved(double rate)
    {
        const double frequency = 200;
        var output = ReadAll(Create(Sine(6, frequency), rate));

        var frames = output.Count / 2;
        var estimate = EstimateFrequency(output, frames / 4, frames * 3 / 4);

        Assert.InRange(estimate / frequency, 0.97, 1.03);
    }

    [Fact]
    public void Output_DoesNotFadeInOrClipAndStaysInRange()
    {
        var output = ReadAll(Create(Sine(3, 250), 1.5));

        Assert.True(output.Max(Math.Abs) <= 1.0f);
        // The first 20 ms must already carry signal (no windowed fade-in).
        Assert.True(output.Take(960).Select(Math.Abs).Max() > 0.2f);
    }

    [Fact]
    public void Seek_ResetsOverlapStateAndRestartsAtTheNewPosition()
    {
        var data = Sine(4, 200);
        var source = new ArraySampleProvider(data, SampleRate, 2);
        var stretcher = new TimeStretchSampleProvider(source, 1.5);
        var warmup = new float[SampleRate];
        Assert.Equal(warmup.Length, stretcher.Read(warmup));

        var target = SampleRate * 2;
        stretcher.Seek(() => source.Position = target * 2);
        var after = new float[2000];
        Assert.Equal(after.Length, stretcher.Read(after));

        // A fresh stretcher started at the same source position produces the identical first block, so
        // nothing from before the seek (overlap tail, buffered input) leaked through.
        var fresh = new ArraySampleProvider(data, SampleRate, 2) { Position = target * 2 };
        var reference = new float[2000];
        new TimeStretchSampleProvider(fresh, 1.5).Read(reference);
        Assert.True(reference.AsSpan().SequenceEqual(after));
    }

    [Fact]
    public void ChangingTheRateMidStream_KeepsEverySourceFrameAccountedFor()
    {
        var input = Sine(6, 200);
        var source = new ArraySampleProvider(input, SampleRate, 2);
        var stretcher = new TimeStretchSampleProvider(source, 1.0);
        var output = new List<float>();
        var buffer = new float[3000];

        void Pull(int times)
        {
            for (var i = 0; i < times; i++)
            {
                output.AddRange(buffer.AsSpan(0, stretcher.Read(buffer)).ToArray());
            }
        }

        Pull(10);
        stretcher.Rate = 2.0;
        Pull(20);
        stretcher.Rate = 1.0;
        Pull(10);
        stretcher.Rate = 0.75;
        output.AddRange(ReadAll(stretcher));

        // Roughly: 10 + 40 + 10 chunks' worth at 1x/2x/1x plus the remainder, never lost or repeated wildly.
        Assert.True(output.Count > input.Length / 2 && output.Count < input.Length * 2);
        Assert.True(output.All(float.IsFinite));
    }

    [Fact]
    public void EmptySource_ProducesNoOutput()
    {
        Assert.Empty(ReadAll(Create([], 1.5)));
    }

    [Theory]
    [InlineData(0.75, 0.75)]
    [InlineData(1.1, 1.0)]
    [InlineData(1.4, 1.5)]
    [InlineData(9, 2.0)]
    [InlineData(-3, 1.0)]
    public void Snap_PicksTheNearestAllowedRate(double requested, double expected) =>
        Assert.Equal(expected, PlaybackRates.Snap(requested));

    [Fact]
    public void Next_CyclesInButtonOrderAndLabelsRead()
    {
        var rate = 1.0;
        var labels = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            rate = PlaybackRates.Next(rate);
            labels.Add(PlaybackRates.Label(rate));
        }

        Assert.Equal(["1.25×", "1.5×", "2.0×", "0.75×", "1.0×"], labels);
    }

    [Fact]
    public async Task PlaybackService_KeepsTheRateAcrossADeviceRebuild()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "two.wav");
        using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2)))
        {
            var data = Sine(3, 180);
            writer.WriteSamples(data, 0, data.Length);
        }

        var players = new List<CapturingPlayer>();
        var service = new PlaybackService(NullLogger<PlaybackService>.Instance, () =>
        {
            var created = new CapturingPlayer();
            players.Add(created);
            return created;
        });
        await service.OpenAsync(path);
        service.PlaybackRate = 1.5;
        Assert.Equal(1.5, service.PlaybackRate);

        players[0].Fault(new AudioDeviceDisconnectedException(unchecked((int)0x88890004)));
        for (var i = 0; i < 300 && players.Count < 2; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(2, players.Count);
        Assert.Equal(1.5, service.PlaybackRate);

        // The replacement plays the same chain: the whole 3 s file comes out as ~2 s, not 3 s.
        var bytes = 0;
        var buffer = new byte[16_384];
        int read;
        while ((read = players[1].Provider!.Read(buffer)) > 0)
        {
            bytes += read;
        }

        var seconds = bytes / (double)(SampleRate * 2 * 4);
        Assert.InRange(seconds / 2.0, 0.97, 1.03);
        await service.DisposeAsync();
    }

    [Fact]
    public async Task PlaybackService_PositionStaysInSourceTimeAndSeekWorksAtSpeed()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "two.wav");
        using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2)))
        {
            var data = Sine(4, 180);
            writer.WriteSamples(data, 0, data.Length);
        }

        var players = new List<CapturingPlayer>();
        var service = new PlaybackService(NullLogger<PlaybackService>.Instance, () =>
        {
            var created = new CapturingPlayer();
            players.Add(created);
            return created;
        });
        await service.OpenAsync(path);
        service.PlaybackRate = 2.0;
        service.Seek(TimeSpan.FromSeconds(1));
        Assert.Equal(TimeSpan.FromSeconds(1), service.Position);
        Assert.Equal(TimeSpan.FromSeconds(4), service.Duration);

        var buffer = new byte[8 * SampleRate / 2];
        Assert.True(players[0].Provider!.Read(buffer) > 0);

        // Half a second of output at 2x consumed about a second of source: position is source time.
        Assert.InRange(service.Position.TotalSeconds, 1.9, 2.3);
        await service.DisposeAsync();
    }

    private sealed class ArraySampleProvider(float[] data, int sampleRate, int channels) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);

        public int Position { get; set; }

        public int Read(Span<float> buffer)
        {
            var count = Math.Min(buffer.Length, data.Length - Position);
            data.AsSpan(Position, count).CopyTo(buffer);
            Position += count;
            return count;
        }
    }

    private sealed class CapturingPlayer : IPlaybackPlayer
    {
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public PlaybackState PlaybackState { get; private set; } = PlaybackState.Stopped;

        public IWaveProvider? Provider { get; private set; }

        public void Init(IWaveProvider waveProvider) => Provider = waveProvider;

        public void Play() => PlaybackState = PlaybackState.Playing;

        public void Pause() => PlaybackState = PlaybackState.Paused;

        public void Stop() => PlaybackState = PlaybackState.Stopped;

        public void Fault(Exception exception)
        {
            PlaybackState = PlaybackState.Stopped;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs(exception));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
