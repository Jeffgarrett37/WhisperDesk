using Microsoft.Extensions.Logging.Abstractions;
using NAudio.Wave;
using WhisperDesk.Audio.Import;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Tests;

public sealed class RecordingImportTests
{
    [Fact]
    public async Task WavImport_CopiesSourceAndCreatesManagedPlaybackRecording()
    {
        using var temporary = new TemporaryDirectory();
        var inputPath = Path.Combine(temporary.Path, "meeting.wav");
        WritePcmWave(inputPath, sampleRate: 16_000, channels: 1);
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

    [Fact]
    public async Task Import_UnsupportedExtension_ThrowsNotSupportedException()
    {
        using var temporary = new TemporaryDirectory();
        var inputPath = Path.Combine(temporary.Path, "clip.txt");
        await File.WriteAllBytesAsync(inputPath, [0, 1, 2, 3]);
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var service = new RecordingImportService(storage, NullLogger<RecordingImportService>.Instance);

        await Assert.ThrowsAsync<NotSupportedException>(() => service.ImportAsync(inputPath));
    }

    [Theory]
    [InlineData(".mp4")]
    [InlineData(".m4a")]
    [InlineData(".mov")]
    [InlineData(".aac")]
    [InlineData(".wma")]
    [InlineData(".flac")]
    public async Task Import_NewExtension_IsAcceptedAndDecodeFailureIsUseful(string extension)
    {
        using var temporary = new TemporaryDirectory();
        var inputPath = Path.Combine(temporary.Path, "garbage" + extension);
        await File.WriteAllBytesAsync(inputPath, [0, 1, 2, 3]);
        var appDataPaths = new AppDataPaths(temporary.Path);
        var storage = new RecordingStorage(appDataPaths);
        var service = new RecordingImportService(storage, NullLogger<RecordingImportService>.Instance);

        var exception = await Assert.ThrowsAsync<NotSupportedException>(() => service.ImportAsync(inputPath));

        Assert.Contains("audio track", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Media Feature Pack", exception.Message, StringComparison.OrdinalIgnoreCase);
        var createdDirectory = Assert.Single(Directory.EnumerateDirectories(appDataPaths.RecordingsDirectory));
        var metadata = await storage.TryLoadMetadataAsync(Path.Combine(createdDirectory, "recording.json"));
        Assert.NotNull(metadata);
        Assert.Equal(RecordingState.Error, metadata.State);
        Assert.Contains(metadata.Errors, error => error.Contains("Media Feature Pack", StringComparison.OrdinalIgnoreCase));
        Assert.False(File.Exists(Path.Combine(createdDirectory, "mix.wav")));
        Assert.Empty(Directory.EnumerateFiles(createdDirectory, "*.part"));
    }

    [Fact]
    public async Task Import_MissingFile_ThrowsFileNotFoundException()
    {
        using var temporary = new TemporaryDirectory();
        var inputPath = Path.Combine(temporary.Path, "missing.wav");
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var service = new RecordingImportService(storage, NullLogger<RecordingImportService>.Instance);

        await Assert.ThrowsAsync<FileNotFoundException>(() => service.ImportAsync(inputPath));
    }

    [Fact]
    public async Task WavImport_ResamplesStereo44100ToStereo48000Float()
    {
        using var temporary = new TemporaryDirectory();
        var inputPath = Path.Combine(temporary.Path, "cd-quality.wav");
        WritePcmWave(inputPath, sampleRate: 44_100, channels: 2);
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var service = new RecordingImportService(storage, NullLogger<RecordingImportService>.Instance);

        var result = await service.ImportAsync(inputPath);

        using var mix = new WaveFileReader(result.MixPath);
        Assert.Equal(48_000, mix.WaveFormat.SampleRate);
        Assert.Equal(2, mix.WaveFormat.Channels);
        Assert.Equal(WaveFormatEncoding.IeeeFloat, mix.WaveFormat.Encoding);
        Assert.InRange(result.Duration.TotalSeconds, 0.95, 1.05);
    }

    [Fact]
    public async Task WavImport_DownmixesMultichannelToStereo()
    {
        using var temporary = new TemporaryDirectory();
        var inputPath = Path.Combine(temporary.Path, "surround.wav");
        WritePcmWave(inputPath, sampleRate: 48_000, channels: 6);
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var service = new RecordingImportService(storage, NullLogger<RecordingImportService>.Instance);

        var result = await service.ImportAsync(inputPath);

        using var mix = new WaveFileReader(result.MixPath);
        Assert.Equal(2, mix.WaveFormat.Channels);
        Assert.Equal(48_000, mix.WaveFormat.SampleRate);
    }

    [Fact]
    public async Task WavImport_PreservesOriginalFileUnchangedAndCopiesItByteForByte()
    {
        using var temporary = new TemporaryDirectory();
        var inputPath = Path.Combine(temporary.Path, "original.wav");
        WritePcmWave(inputPath, sampleRate: 16_000, channels: 1);
        var originalBytes = await File.ReadAllBytesAsync(inputPath);
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var service = new RecordingImportService(storage, NullLogger<RecordingImportService>.Instance);

        var result = await service.ImportAsync(inputPath);

        var importedBytes = await File.ReadAllBytesAsync(result.ImportedAudioPath!);
        Assert.Equal(originalBytes, importedBytes);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(inputPath));
    }

    [Fact]
    public async Task Mp3Import_GeneratedFixtureUsesRealDecoderAndCopiesSourceByteForByte()
    {
        using var temporary = new TemporaryDirectory();
        var inputPath = Path.Combine(temporary.Path, "generated.mp3");
        WriteEncodedAudio(inputPath, aac: false);
        var originalBytes = await File.ReadAllBytesAsync(inputPath);
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var service = new RecordingImportService(storage, NullLogger<RecordingImportService>.Instance);

        var result = await service.ImportAsync(inputPath);

        Assert.NotNull(result.ImportedAudioPath);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(result.ImportedAudioPath));
        Assert.True(File.Exists(result.MixPath));
        Assert.InRange(result.Duration.TotalSeconds, 0.95, 1.05);
    }

    [Fact]
    public async Task Mp4Import_ExtractsAudioWithoutCreatingManagedVideoCopy()
    {
        using var temporary = new TemporaryDirectory();
        var inputPath = Path.Combine(temporary.Path, "generated.mp4");
        WriteEncodedAudio(inputPath, aac: true);
        var originalBytes = await File.ReadAllBytesAsync(inputPath);
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var service = new RecordingImportService(storage, NullLogger<RecordingImportService>.Instance);

        var result = await service.ImportAsync(inputPath);

        Assert.Null(result.Metadata.ImportedAudio?.ManagedFile);
        Assert.Null(result.ImportedAudioPath);
        Assert.True(File.Exists(result.MixPath));
        Assert.Empty(Directory.EnumerateFiles(result.DirectoryPath, "import.*"));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(inputPath));
        Assert.InRange(result.Duration.TotalSeconds, 0.95, 1.05);
    }

    [Fact]
    public async Task ImportedAudioMetadata_NullManagedFile_RoundTrips()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var createdAt = DateTimeOffset.Now;
        var paths = await storage.CreateSessionAsync(createdAt);
        var metadata = new RecordingMetadata
        {
            Id = paths.Id,
            CreatedAt = createdAt,
            State = RecordingState.Completed,
            Microphone = new MicrophoneMetadata(),
            ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
            ImportedAudio = new ImportedAudioMetadata
            {
                OriginalFileName = "video.mp4",
                ManagedFile = null,
                Extension = ".mp4",
            },
        };

        await storage.SaveMetadataAsync(paths, metadata);
        var loaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);

        Assert.NotNull(loaded);
        Assert.Null(loaded.ImportedAudio?.ManagedFile);
        Assert.Null(new RecordingCatalogItem(paths.DirectoryPath, loaded).ImportedAudioPath);
    }

    [Fact]
    public async Task Import_CorruptWav_RecordsErrorStateAndDoesNotAppearInHistory()
    {
        using var temporary = new TemporaryDirectory();
        var inputPath = Path.Combine(temporary.Path, "corrupt.wav");
        await File.WriteAllBytesAsync(inputPath, [0x52, 0x49, 0x46, 0x46, 0x00, 0x00, 0x00, 0x00]);
        var appDataPaths = new AppDataPaths(temporary.Path);
        var storage = new RecordingStorage(appDataPaths);
        var service = new RecordingImportService(storage, NullLogger<RecordingImportService>.Instance);

        await Assert.ThrowsAnyAsync<Exception>(() => service.ImportAsync(inputPath));

        Assert.Empty(await storage.GetHistoryAsync());
        var createdDirectory = Assert.Single(Directory.EnumerateDirectories(appDataPaths.RecordingsDirectory));
        var metadata = await storage.TryLoadMetadataAsync(Path.Combine(createdDirectory, "recording.json"));
        Assert.NotNull(metadata);
        Assert.Equal(RecordingState.Error, metadata.State);
        Assert.NotEmpty(metadata.Errors);
    }

    private static void WritePcmWave(string path, int sampleRate, int channels)
    {
        using var writer = new WaveFileWriter(path, new WaveFormat(sampleRate, 16, channels));
        var frameCount = sampleRate;
        var buffer = new byte[frameCount * channels * sizeof(short)];
        for (var frame = 0; frame < frameCount; frame++)
        {
            var sample = (short)(Math.Sin(2 * Math.PI * 440 * frame / sampleRate) * short.MaxValue * 0.2);
            for (var channel = 0; channel < channels; channel++)
            {
                var offset = ((frame * channels) + channel) * sizeof(short);
                BitConverter.TryWriteBytes(buffer.AsSpan(offset, sizeof(short)), sample);
            }
        }

        writer.Write(buffer);
    }

    private static void WriteEncodedAudio(string path, bool aac)
    {
        const int sampleRate = 44_100;
        var format = new WaveFormat(sampleRate, 16, 1);
        var buffer = new byte[format.AverageBytesPerSecond];
        for (var frame = 0; frame < sampleRate; frame++)
        {
            var sample = (short)(Math.Sin(2 * Math.PI * 440 * frame / sampleRate) * short.MaxValue * 0.2);
            BitConverter.TryWriteBytes(buffer.AsSpan(frame * sizeof(short), sizeof(short)), sample);
        }

        using var stream = new MemoryStream(buffer, writable: false);
        using var provider = new RawSourceWaveStream(stream, format);
        if (aac)
        {
            MediaFoundationEncoder.EncodeToAac(provider, path, 128_000);
        }
        else
        {
            MediaFoundationEncoder.EncodeToMp3(provider, path, 128_000);
        }
    }
}
