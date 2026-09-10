using Microsoft.Extensions.Logging.Abstractions;
using NAudio.Wave;
using WhisperDesk.Audio.Recovery;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Tests;

public sealed class RecordingRecoveryTests
{
    private const int SampleRate = 48_000;
    private const int Channels = 2;
    private const int BlockAlign = Channels * sizeof(float);

    [Fact]
    public async Task Recover_InterruptedMicrophoneRecording_RegeneratesMixAndFinalizesMetadata()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        await WriteStaleFloatWaveAsync(paths.MicrophoneFile, frames: SampleRate); // ~1s, header left stale
        await storage.SaveMetadataAsync(paths, InterruptedMetadata(paths.Id, micFile: "mic.wav"));

        var outcome = await CreateService(storage).RecoverInterruptedRecordingsAsync();

        Assert.Equal(1, outcome.RecoveredCount);
        Assert.Equal(0, outcome.FailedCount);
        Assert.True(File.Exists(paths.MixFile));

        var reloaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);
        Assert.NotNull(reloaded);
        Assert.Equal(RecordingState.Completed, reloaded.State);
        Assert.True(reloaded.Recovered);
        Assert.True(reloaded.DurationMs > 0);
        Assert.NotEmpty(reloaded.Errors);

        var history = await storage.GetHistoryAsync();
        Assert.Contains(history, item => item.Metadata.Id == paths.Id);
    }

    [Fact]
    public async Task Recover_UnequalSources_MixesToLongerDuration()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        await WriteStaleFloatWaveAsync(paths.MicrophoneFile, frames: SampleRate);           // 1s
        await WriteStaleFloatWaveAsync(paths.ComputerFile, frames: 3 * SampleRate);         // 3s
        await storage.SaveMetadataAsync(paths, InterruptedMetadata(paths.Id, micFile: "mic.wav", computerFile: "computer.wav"));

        var outcome = await CreateService(storage).RecoverInterruptedRecordingsAsync();

        Assert.Equal(1, outcome.RecoveredCount);
        using var mix = new WaveFileReader(paths.MixFile);
        Assert.InRange(mix.TotalTime.TotalSeconds, 2.99, 3.01);
    }

    [Fact]
    public async Task Recover_CompletedRecording_IsLeftUntouched()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = InterruptedMetadata(paths.Id, micFile: "mic.wav");
        metadata.State = RecordingState.Completed;
        metadata.MixFile = "mix.wav";
        metadata.DurationMs = 1_234;
        await File.WriteAllBytesAsync(paths.MixFile, [0]);
        await storage.SaveMetadataAsync(paths, metadata);

        var outcome = await CreateService(storage).RecoverInterruptedRecordingsAsync();

        Assert.Equal(0, outcome.RecoveredCount);
        var reloaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);
        Assert.False(reloaded!.Recovered);
        Assert.Equal(1_234, reloaded.DurationMs);
    }

    [Fact]
    public async Task Recover_ErrorRecording_IsLeftUntouched()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = InterruptedMetadata(paths.Id, micFile: "mic.wav");
        metadata.State = RecordingState.Error;
        metadata.Errors.Add("Original diagnostic evidence");
        await WriteStaleFloatWaveAsync(paths.MicrophoneFile, frames: SampleRate);
        await storage.SaveMetadataAsync(paths, metadata);

        var outcome = await CreateService(storage).RecoverInterruptedRecordingsAsync();

        Assert.Equal(0, outcome.RecoveredCount);
        Assert.Equal(0, outcome.FailedCount);
        var reloaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);
        Assert.Equal(RecordingState.Error, reloaded!.State);
        Assert.False(reloaded.Recovered);
        Assert.Equal(["Original diagnostic evidence"], reloaded.Errors);
        Assert.False(File.Exists(paths.MixFile));
    }

    [Fact]
    public async Task Recover_SourceAudioPresentButUnmixable_EndsAsErrorNotStuckRecording()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);

        // A real file with audio bytes, but a sample rate the synchronized mixer rejects (44.1 kHz, not
        // the canonical 48 kHz stereo float; ToSampleProvider does not resample). Recovery must not
        // loop on this folder forever.
        await using (var writer = new WaveFileWriter(paths.MicrophoneFile, WaveFormat.CreateIeeeFloatWaveFormat(44_100, 2)))
        {
            writer.WriteSamples(new float[44_100 * 2], 0, 44_100 * 2);
        }

        await storage.SaveMetadataAsync(paths, InterruptedMetadata(paths.Id, micFile: "mic.wav"));

        var outcome = await CreateService(storage).RecoverInterruptedRecordingsAsync();

        Assert.Equal(0, outcome.RecoveredCount);
        Assert.Equal(1, outcome.FailedCount);
        var reloaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);
        Assert.Equal(RecordingState.Error, reloaded!.State);
        Assert.True(reloaded.Recovered);
        Assert.False(File.Exists(paths.MixFile));

        // A second startup must leave it alone (no longer in an interrupted state).
        var second = await CreateService(storage).RecoverInterruptedRecordingsAsync();
        Assert.Equal(0, second.RecoveredCount);
        Assert.Equal(0, second.FailedCount);
    }

    [Fact]
    public async Task Recover_NoUsableAudio_EndsAsErrorNotStuckRecording()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        // Metadata claims a microphone track, but no file was ever written.
        await storage.SaveMetadataAsync(paths, InterruptedMetadata(paths.Id, micFile: "mic.wav"));

        var outcome = await CreateService(storage).RecoverInterruptedRecordingsAsync();

        Assert.Equal(0, outcome.RecoveredCount);
        Assert.Equal(1, outcome.FailedCount);
        var reloaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);
        Assert.Equal(RecordingState.Error, reloaded!.State);
        Assert.True(reloaded.Recovered);
        Assert.False(File.Exists(paths.MixFile));
    }

    private static RecordingRecoveryService CreateService(RecordingStorage storage) =>
        new(storage, NullLogger<RecordingRecoveryService>.Instance);

    private static RecordingMetadata InterruptedMetadata(string id, string? micFile = null, string? computerFile = null) => new()
    {
        Id = id,
        CreatedAt = DateTimeOffset.Now,
        State = RecordingState.Recording,
        Microphone = new MicrophoneMetadata { Enabled = micFile is not null, File = micFile },
        ComputerAudio = new ComputerAudioMetadata
        {
            Mode = computerFile is null ? ComputerAudioMode.None : ComputerAudioMode.System,
            File = computerFile,
        },
    };

    private static async Task WriteStaleFloatWaveAsync(string path, int frames)
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);
        await using (var writer = new WaveFileWriter(path, format))
        {
            var buffer = new float[Channels * 480];
            var written = 0;
            while (written < frames)
            {
                var take = Math.Min(480, frames - written);
                writer.WriteSamples(buffer, 0, take * Channels);
                written += take;
            }
        }

        // Append unflushed frame bytes so the header understates the real length, like a hard crash.
        await using var append = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None);
        await append.WriteAsync(new byte[10 * BlockAlign]);
    }
}
