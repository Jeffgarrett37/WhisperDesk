using Microsoft.Extensions.Logging;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Audio.Import;

public sealed class RecordingImportService(
    IRecordingStorage storage,
    ILogger<RecordingImportService> logger) : IRecordingImportService
{
    private const int SampleRate = 48_000;
    private const int Channels = 2;
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".wav", ".mp3" };

    public async Task<RecordingCatalogItem> ImportAsync(
        string sourcePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var source = Path.GetFullPath(sourcePath);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException("The selected audio file does not exist.", source);
        }

        var extension = Path.GetExtension(source);
        if (!SupportedExtensions.Contains(extension))
        {
            throw new NotSupportedException("WhisperDesk imports WAV and MP3 audio in this release.");
        }

        var createdAt = DateTimeOffset.Now;
        var paths = await storage.CreateSessionAsync(createdAt, cancellationToken).ConfigureAwait(false);
        var managedFileName = "import" + extension.ToLowerInvariant();
        var managedPath = Path.Combine(paths.DirectoryPath, managedFileName);
        var metadata = new RecordingMetadata
        {
            Id = paths.Id,
            CreatedAt = createdAt,
            Name = Path.GetFileNameWithoutExtension(source),
            State = RecordingState.Preparing,
            Microphone = new MicrophoneMetadata { Enabled = false },
            ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
            ImportedAudio = new ImportedAudioMetadata
            {
                OriginalFileName = Path.GetFileName(source),
                ManagedFile = managedFileName,
                Extension = extension.ToLowerInvariant(),
            },
        };
        await storage.SaveMetadataAsync(paths, metadata, cancellationToken).ConfigureAwait(false);

        try
        {
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(managedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, FileOptions.Asynchronous))
            {
                await input.CopyToAsync(output, 128 * 1024, cancellationToken).ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            var duration = await CreateMixAsync(managedPath, paths.MixFile, cancellationToken).ConfigureAwait(false);
            metadata.DurationMs = (long)Math.Round(duration.TotalMilliseconds);
            metadata.MixFile = Path.GetFileName(paths.MixFile);
            metadata.State = RecordingState.Completed;
            await storage.SaveMetadataAsync(paths, metadata, cancellationToken).ConfigureAwait(false);
            logger.LogInformation(
                "Imported audio {OriginalFileName} into recording {RecordingId}; duration {DurationMs} ms",
                metadata.ImportedAudio.OriginalFileName,
                metadata.Id,
                metadata.DurationMs);
            return new RecordingCatalogItem(paths.DirectoryPath, metadata);
        }
        catch (Exception exception)
        {
            metadata.State = RecordingState.Error;
            metadata.Errors.Add($"Import failed: {exception.Message}");
            await storage.SaveMetadataAsync(paths, metadata, CancellationToken.None).ConfigureAwait(false);
            logger.LogError(exception, "Audio import failed for {SourcePath}", source);
            throw;
        }
    }

    private static Task<TimeSpan> CreateMixAsync(
        string sourcePath,
        string destinationPath,
        CancellationToken cancellationToken) =>
        Task.Run(() => CreateMix(sourcePath, destinationPath, cancellationToken), cancellationToken);

    private static TimeSpan CreateMix(
        string sourcePath,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        using var reader = new AudioFileReader(sourcePath);
        ISampleProvider provider = reader;
        if (provider.WaveFormat.Channels > 2)
        {
            provider = new AveragingMonoSampleProvider(provider);
        }

        if (provider.WaveFormat.SampleRate != SampleRate)
        {
            provider = new WdlResamplingSampleProvider(provider, SampleRate);
        }

        if (provider.WaveFormat.Channels == 1)
        {
            provider = new MonoToStereoSampleProvider(provider);
        }

        if (provider.WaveFormat.Channels != Channels)
        {
            throw new NotSupportedException($"Audio with {provider.WaveFormat.Channels} channels could not be imported.");
        }

        using var writer = new WaveFileWriter(destinationPath, WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels));
        var buffer = new float[SampleRate / 5 * Channels];
        long samplesWritten = 0;
        int read;
        while ((read = provider.Read(buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.WriteSamples(buffer, 0, read);
            samplesWritten += read;
        }

        return TimeSpan.FromSeconds(samplesWritten / (double)(SampleRate * Channels));
    }

    private sealed class AveragingMonoSampleProvider(ISampleProvider source) : ISampleProvider
    {
        private readonly float[] sourceBuffer = new float[32 * 1024];

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);

        public int Read(Span<float> buffer)
        {
            var channels = source.WaveFormat.Channels;
            var requested = Math.Min(sourceBuffer.Length, buffer.Length * channels);
            requested -= requested % channels;
            var read = source.Read(sourceBuffer.AsSpan(0, requested));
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
