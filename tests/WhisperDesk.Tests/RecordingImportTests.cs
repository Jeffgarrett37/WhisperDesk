using Microsoft.Extensions.Logging.Abstractions;
using NAudio.Wave;
using WhisperDesk.Audio.Import;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Tests;

public sealed class RecordingImportTests
{
    [Fact]
    public async Task WavImport_CopiesSourceAndCreatesManagedPlaybackRecording()
    {
        using var temporary = new TemporaryDirectory();
        var inputPath = Path.Combine(temporary.Path, "meeting.wav");
        WritePcmWave(inputPath);
        var paths = new AppDataPaths(temporary.Path);
        var storage = new RecordingStorage(paths);
        var service = new RecordingImportService(storage, NullLogger<RecordingImportService>.Instance);

        var result = await service.ImportAsync(inputPath);

        Assert.True(File.Exists(result.ImportedAudioPath));
        Assert.True(File.Exists(result.MixPath));
        Assert.Equal("meeting", result.DisplayName);
        Assert.InRange(result.Duration.TotalSeconds, 0.99, 1.01);
        using var mix = new WaveFileReader(result.MixPath);
        Assert.Equal(48_000, mix.WaveFormat.SampleRate);
        Assert.Equal(2, mix.WaveFormat.Channels);
        Assert.Equal(WaveFormatEncoding.IeeeFloat, mix.WaveFormat.Encoding);
        Assert.Single(await storage.GetHistoryAsync());
    }

    private static void WritePcmWave(string path)
    {
        const int sampleRate = 16_000;
        using var writer = new WaveFileWriter(path, new WaveFormat(sampleRate, 16, 1));
        var buffer = new byte[sampleRate * sizeof(short)];
        for (var frame = 0; frame < sampleRate; frame++)
        {
            var sample = (short)(Math.Sin(2 * Math.PI * 440 * frame / sampleRate) * short.MaxValue * 0.2);
            BitConverter.TryWriteBytes(buffer.AsSpan(frame * sizeof(short), sizeof(short)), sample);
        }

        writer.Write(buffer);
    }
}
