using NAudio.Extras;
using NAudio.Wave;
using WhisperDesk.Audio.Capture;

namespace WhisperDesk.Tests;

public sealed class AudioTimelineTests
{
    private const int SampleRate = 48_000;
    private const int Channels = 2;

    [Fact]
    public void CaptureMixerInput_AdaptsMono44100PcmToStereo48000Float()
    {
        var sourceFormat = new WaveFormat(44_100, 16, 1);
        var targetFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);
        var input = new CaptureMixerInput(sourceFormat, targetFormat, TimeSpan.FromSeconds(2));
        var sourceBytes = CreateMonoPcm16Tone(44_100, 440, 0.5f);
        input.AddSamples(sourceBytes);
        var converted = new float[SampleRate * Channels];

        var read = input.SampleProvider.Read(converted);

        Assert.Equal(converted.Length, read);
        for (var frame = 0; frame < 1000; frame++)
        {
            Assert.InRange(Math.Abs(converted[frame * 2] - converted[(frame * 2) + 1]), 0, 0.0001f);
        }

        Assert.InRange(CalculateRms(converted), 0.30, 0.40);
    }

    [Fact]
    public void SixtySecondSeparatedTimeline_PreservesDelayedComputerAudioAndSafeMix()
    {
        using var temporary = new TemporaryDirectory();
        var microphoneFile = Path.Combine(temporary.Path, "mic.wav");
        var computerFile = Path.Combine(temporary.Path, "computer.wav");
        var mixFile = Path.Combine(temporary.Path, "mix.wav");
        var targetFrames = 60L * SampleRate;

        WriteSyntheticWave(microphoneFile, targetFrames, (frame, _) => Tone(frame, 440, 0.4f));
        WriteSyntheticWave(computerFile, targetFrames, (frame, _) =>
        {
            var seconds = frame / (double)SampleRate;
            return seconds is >= 20 and < 30 ? Tone(frame, 660, 0.8f) : 0f;
        });

        SynchronizedMixWriter.Create(microphoneFile, computerFile, mixFile, targetFrames);

        AssertWaveDuration(microphoneFile, 60);
        AssertWaveDuration(computerFile, 60);
        AssertWaveDuration(mixFile, 60);
        Assert.InRange(ReadWindowRms(computerFile, 5), 0, 0.00001);
        Assert.InRange(ReadWindowRms(computerFile, 25), 0.50, 0.62);
        Assert.InRange(ReadWindowRms(computerFile, 45), 0, 0.00001);
        Assert.InRange(ReadWindowRms(mixFile, 5), 0.13, 0.15);
        Assert.InRange(ReadWindowRms(mixFile, 25), 0.30, 0.34);
        Assert.InRange(ReadPeak(mixFile), 0.55, 0.61);
    }

    private static byte[] CreateMonoPcm16Tone(int sampleRate, double frequency, float amplitude)
    {
        var result = new byte[sampleRate * sizeof(short)];
        for (var frame = 0; frame < sampleRate; frame++)
        {
            var sample = (short)(Math.Sin(2 * Math.PI * frequency * frame / sampleRate) * amplitude * short.MaxValue);
            BitConverter.TryWriteBytes(result.AsSpan(frame * sizeof(short), sizeof(short)), sample);
        }

        return result;
    }

    private static void WriteSyntheticWave(string path, long frames, Func<long, int, float> sampleFactory)
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);
        using var writer = new WaveFileWriter(path, format);
        var buffer = new float[SampleRate / 10 * Channels];
        var written = 0L;
        while (written < frames)
        {
            var framesThisPass = (int)Math.Min(buffer.Length / Channels, frames - written);
            for (var frame = 0; frame < framesThisPass; frame++)
            {
                for (var channel = 0; channel < Channels; channel++)
                {
                    buffer[(frame * Channels) + channel] = sampleFactory(written + frame, channel);
                }
            }

            writer.WriteSamples(buffer, 0, framesThisPass * Channels);
            written += framesThisPass;
        }
    }

    private static float Tone(long frame, double frequency, float amplitude) =>
        (float)(Math.Sin(2 * Math.PI * frequency * frame / SampleRate) * amplitude);

    private static void AssertWaveDuration(string path, double expectedSeconds)
    {
        using var reader = new WaveFileReader(path);
        Assert.Equal(SampleRate, reader.WaveFormat.SampleRate);
        Assert.Equal(Channels, reader.WaveFormat.Channels);
        Assert.InRange(reader.TotalTime.TotalSeconds, expectedSeconds - 0.001, expectedSeconds + 0.001);
    }

    private static double ReadWindowRms(string path, double startSeconds)
    {
        using var reader = new WaveFileReader(path);
        reader.Position = (long)(startSeconds * SampleRate) * reader.WaveFormat.BlockAlign;
        var provider = reader.ToSampleProvider();
        var buffer = new float[SampleRate / 10 * Channels];
        var read = provider.Read(buffer);
        return CalculateRms(buffer.AsSpan(0, read));
    }

    private static double ReadPeak(string path)
    {
        using var reader = new WaveFileReader(path);
        var provider = reader.ToSampleProvider();
        var buffer = new float[SampleRate / 10 * Channels];
        var peak = 0d;
        int read;
        while ((read = provider.Read(buffer)) > 0)
        {
            for (var index = 0; index < read; index++)
            {
                peak = Math.Max(peak, Math.Abs(buffer[index]));
            }
        }

        return peak;
    }

    private static double CalculateRms(ReadOnlySpan<float> samples)
    {
        var sum = 0d;
        foreach (var sample in samples)
        {
            sum += sample * sample;
        }

        return Math.Sqrt(sum / samples.Length);
    }
}
