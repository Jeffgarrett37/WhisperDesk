using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Tests;

public sealed class RecordingStorageTests
{
    [Fact]
    public async Task CreateSession_UsesUniqueIdsAndDirectories()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var localTime = new DateTime(2026, 9, 9, 9, 31, 42, DateTimeKind.Unspecified);
        var timestamp = new DateTimeOffset(localTime, TimeZoneInfo.Local.GetUtcOffset(localTime));

        var first = await storage.CreateSessionAsync(timestamp);
        var second = await storage.CreateSessionAsync(timestamp);

        Assert.NotEqual(first.Id, second.Id);
        Assert.NotEqual(first.DirectoryPath, second.DirectoryPath);
        Assert.True(Directory.Exists(first.DirectoryPath));
        Assert.True(Directory.Exists(second.DirectoryPath));
        Assert.EndsWith("2026-09-09_09-31-42", first.DirectoryPath, StringComparison.Ordinal);
        Assert.EndsWith("2026-09-09_09-31-42_2", second.DirectoryPath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Metadata_RoundTripsAndAppearsInHistory()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = CreateMetadata(paths.Id, RecordingState.Completed);
        metadata.DurationMs = 60_000;
        metadata.MixFile = "mix.wav";
        await File.WriteAllBytesAsync(paths.MixFile, [0]);

        await storage.SaveMetadataAsync(paths, metadata);
        var loaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);
        var history = await storage.GetHistoryAsync();

        Assert.NotNull(loaded);
        Assert.Equal(paths.Id, loaded.Id);
        Assert.Equal(60_000, loaded.DurationMs);
        Assert.Single(history);
        Assert.Equal(paths.Id, history[0].Metadata.Id);
    }

    [Fact]
    public async Task MalformedMetadata_IsIgnored()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        await File.WriteAllTextAsync(paths.MetadataFile, "{ this is not JSON");

        var loaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);
        var history = await storage.GetHistoryAsync();

        Assert.Null(loaded);
        Assert.Empty(history);
    }

    private static RecordingMetadata CreateMetadata(string id, RecordingState state) => new()
    {
        Id = id,
        CreatedAt = DateTimeOffset.Now,
        State = state,
        Microphone = new MicrophoneMetadata { Enabled = true, DeviceId = "mic-id", FriendlyName = "Test mic" },
        ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
    };
}
