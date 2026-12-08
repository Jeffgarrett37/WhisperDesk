using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace WhisperDesk.Transcription;

public sealed class AudioTranscriptionPreprocessor : IAudioPreprocessor
{
    private const int TargetSampleRate = 16_000;

    public Task<PreprocessedAudio> PrepareAsync(
        string sourcePath,
        string recordingDirectory,
        string sourceName,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Prepare(sourcePath, recordingDirectory, sourceName, cancellationToken), cancellationToken);

    private static PreprocessedAudio Prepare(
        string sourcePath,
        string recordingDirectory,
        string sourceName,
        CancellationToken cancellationToken)
    {
        var workDirectory = Path.Combine(recordingDirectory, ".transcription-work");
        Directory.CreateDirectory(workDirectory);
        var destinationPath = Path.Combine(workDirectory, $"{sourceName}-{Guid.NewGuid():N}.wav");

        try
        {
            using var reader = new AudioFileReader(sourcePath);
            var duration = reader.TotalTime;
            ISampleProvider provider = reader;
            if (provider.WaveFormat.Channels != 1)
            {
                provider = new AveragingMonoSampleProvider(provider);
            }

            if (provider.WaveFormat.SampleRate != TargetSampleRate)
            {
                provider = new WdlResamplingSampleProvider(provider, TargetSampleRate);
            }

            var pcmProvider = new SampleToWaveProvider16(provider);
            using var writer = new WaveFileWriter(destinationPath, pcmProvider.WaveFormat);
            var buffer = new byte[64 * 1024];
            int read;
            while ((read = pcmProvider.Read(buffer)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                writer.Write(buffer, 0, read);
            }

            return new PreprocessedAudio(destinationPath, duration);
        }
        catch
        {
            File.Delete(destinationPath);
            throw;
        }
    }

    private sealed class AveragingMonoSampleProvider(ISampleProvider source) : ISampleProvider
    {
        private readonly float[] sourceBuffer = new float[32 * 1024];

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);

        public int Read(Span<float> buffer)
        {
            var channels = source.WaveFormat.Channels;
            var requestedSourceSamples = Math.Min(sourceBuffer.Length, buffer.Length * channels);
            requestedSourceSamples -= requestedSourceSamples % channels;
            var read = source.Read(sourceBuffer.AsSpan(0, requestedSourceSamples));
            var frames = read / channels;
            for (var frame = 0; frame < frames; frame++)
            {
                var sum = 0f;
                for (var channel = 0; channel < channels; channel++)
                {
                    sum += sourceBuffer[(frame * channels) + channel];
                }

                buffer[frame] = sum / channels;
            }

            return frames;
        }
    }
}

/// <summary>Converts a source track to a temporary 16 kHz mono PCM file; a seam so callers can be tested without audio files.</summary>
public interface IAudioPreprocessor
{
    Task<PreprocessedAudio> PrepareAsync(
        string sourcePath,
        string recordingDirectory,
        string sourceName,
        CancellationToken cancellationToken = default);
}

public sealed class PreprocessedAudio(string filePath, TimeSpan duration) : IAsyncDisposable
{
    public string FilePath { get; } = filePath;

    public TimeSpan Duration { get; } = duration;

    public ValueTask DisposeAsync()
    {
        var directory = Path.GetDirectoryName(FilePath);
        File.Delete(FilePath);
        if (directory is not null && Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Directory.Delete(directory);
        }

        return ValueTask.CompletedTask;
    }
}
