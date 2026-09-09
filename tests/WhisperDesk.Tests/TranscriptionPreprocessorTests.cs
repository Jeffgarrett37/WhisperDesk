using NAudio.Wave;
using WhisperDesk.Transcription;

namespace WhisperDesk.Tests;

public sealed class TranscriptionPreprocessorTests
{
    [Fact]
    public async Task Prepare_ConvertsStereoFloat48KToMonoPcm16KWithoutChangingOriginal()
    {
        using var temporary = new TemporaryDirectory();
        var source = Path.Combine(temporary.Path, "source.wav");
        WriteStereoFloatTone(source, seconds: 1);
        var originalBytes = await File.ReadAllBytesAsync(source);
        var preprocessor = new AudioTranscriptionPreprocessor();

        await using (var prepared = await preprocessor.PrepareAsync(source, temporary.Path, "mic"))
        {
            using var reader = new WaveFileReader(prepared.FilePath);
            Assert.Equal(16_000, reader.WaveFormat.SampleRate);
            Assert.Equal(1, reader.WaveFormat.Channels);
            Assert.Equal(16, reader.WaveFormat.BitsPerSample);
            Assert.Equal(WaveFormatEncoding.Pcm, reader.WaveFormat.Encoding);
            Assert.InRange(reader.TotalTime.TotalSeconds, 0.99, 1.01);
        }

        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(source));
        Assert.False(Directory.Exists(Path.Combine(temporary.Path, ".transcription-work")));
    }

    [Fact]
    public async Task Prepare_HonorsPreCanceledOperation()
    {
        using var temporary = new TemporaryDirectory();
        var source = Path.Combine(temporary.Path, "source.wav");
        WriteStereoFloatTone(source, seconds: 1);
        var preprocessor = new AudioTranscriptionPreprocessor();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => preprocessor.PrepareAsync(source, temporary.Path, "mic", cancellation.Token));
    }

    private static void WriteStereoFloatTone(string path, int seconds)
    {
        const int sampleRate = 48_000;
        const int channels = 2;
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels));
        var samples = new float[sampleRate / 10 * channels];
        for (var block = 0; block < seconds * 10; block++)
        {
            for (var frame = 0; frame < samples.Length / channels; frame++)
            {
                var absoluteFrame = (block * sampleRate / 10) + frame;
                var value = (float)(Math.Sin(2 * Math.PI * 440 * absoluteFrame / sampleRate) * 0.25);
                samples[frame * channels] = value;
                samples[(frame * channels) + 1] = value;
            }

            writer.WriteSamples(samples, 0, samples.Length);
        }
    }
}
