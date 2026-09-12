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

    [Fact]
    public async Task RenameAsync_PersistsTrimmedNameAndUpdatesHistory()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = CreateMetadata(paths.Id, RecordingState.Completed);
        metadata.MixFile = "mix.wav";
        await File.WriteAllBytesAsync(paths.MixFile, [0]);
        await storage.SaveMetadataAsync(paths, metadata);
        var recording = new RecordingCatalogItem(paths.DirectoryPath, metadata);

        await storage.RenameAsync(recording, "  New Name  ");

        Assert.Equal("New Name", recording.Metadata.Name);
        var reloaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);
        Assert.Equal("New Name", reloaded?.Name);
        var history = await storage.GetHistoryAsync();
        Assert.Equal("New Name", history.Single().DisplayName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RenameAsync_EmptyOrWhitespaceName_Throws(string name)
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = CreateMetadata(paths.Id, RecordingState.Completed);
        var recording = new RecordingCatalogItem(paths.DirectoryPath, metadata);

        await Assert.ThrowsAsync<ArgumentException>(() => storage.RenameAsync(recording, name));
    }

    [Fact]
    public async Task RenameAsync_SaveFailure_RevertsInMemoryName()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = CreateMetadata(paths.Id, RecordingState.Completed);
        metadata.Name = "Original";
        var recording = new RecordingCatalogItem(paths.DirectoryPath, metadata);

        // Replace the recording directory with a plain file so SaveMetadataAsync's
        // Directory.CreateDirectory(paths.DirectoryPath) throws deterministically.
        Directory.Delete(paths.DirectoryPath);
        await File.WriteAllTextAsync(paths.DirectoryPath, "not a directory");

        await Assert.ThrowsAnyAsync<Exception>(() => storage.RenameAsync(recording, "New Name"));

        Assert.Equal("Original", recording.Metadata.Name);
    }

    [Fact]
    public async Task SetTagsAsync_NormalizesAndPersistsTags()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = CreateMetadata(paths.Id, RecordingState.Completed);
        await storage.SaveMetadataAsync(paths, metadata);
        var recording = new RecordingCatalogItem(paths.DirectoryPath, metadata);

        await storage.SetTagsAsync(recording, ["  Interview  ", "Interview", "Podcast"]);

        Assert.Equal(["Interview", "Podcast"], recording.Metadata.Tags);
        var reloaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);
        Assert.Equal(["Interview", "Podcast"], reloaded?.Tags);
    }

    [Fact]
    public async Task RecordingJsonWithoutTags_LoadsWithEmptyList()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        await File.WriteAllTextAsync(
            paths.MetadataFile,
            $$"""
            {
              "id": "{{paths.Id}}",
              "createdAt": "2026-09-09T09:31:42+00:00",
              "state": "Completed",
              "microphone": { "enabled": true },
              "computerAudio": { "mode": "None" }
            }
            """);

        var loaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);

        Assert.NotNull(loaded);
        Assert.Empty(loaded!.Tags);
    }

    [Fact]
    public async Task GetHistoryAsync_RoundTripsTags()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = CreateMetadata(paths.Id, RecordingState.Completed);
        metadata.MixFile = "mix.wav";
        metadata.Tags = ["Interview", "Podcast"];
        await File.WriteAllBytesAsync(paths.MixFile, [0]);
        await storage.SaveMetadataAsync(paths, metadata);

        var history = await storage.GetHistoryAsync();

        Assert.Equal(["Interview", "Podcast"], history.Single().Metadata.Tags);
    }

    [Fact]
    public async Task SetTagsAsync_SaveFailure_RevertsInMemoryTags()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = CreateMetadata(paths.Id, RecordingState.Completed);
        metadata.Tags = ["Original"];
        var recording = new RecordingCatalogItem(paths.DirectoryPath, metadata);

        // Replace the recording directory with a plain file so SaveMetadataAsync's
        // Directory.CreateDirectory(paths.DirectoryPath) throws deterministically.
        Directory.Delete(paths.DirectoryPath);
        await File.WriteAllTextAsync(paths.DirectoryPath, "not a directory");

        await Assert.ThrowsAnyAsync<Exception>(() => storage.SetTagsAsync(recording, ["New Tag"]));

        Assert.Equal(["Original"], recording.Metadata.Tags);
    }

    [Fact]
    public async Task DeleteAsync_RemovesDirectoryAndDropsFromHistory()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = CreateMetadata(paths.Id, RecordingState.Completed);
        metadata.MixFile = "mix.wav";
        await File.WriteAllBytesAsync(paths.MixFile, [0]);
        await storage.SaveMetadataAsync(paths, metadata);
        var recording = new RecordingCatalogItem(paths.DirectoryPath, metadata);

        await storage.DeleteAsync(recording);

        Assert.False(Directory.Exists(paths.DirectoryPath));
        Assert.Empty(await storage.GetHistoryAsync());
    }

    [Fact]
    public async Task DeleteAsync_DirectoryOutsideRecordingsRoot_Throws()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var outsideDirectory = Path.Combine(temporary.Path, "not-a-recording");
        Directory.CreateDirectory(outsideDirectory);
        var metadata = CreateMetadata("outside-id", RecordingState.Completed);
        var recording = new RecordingCatalogItem(outsideDirectory, metadata);

        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.DeleteAsync(recording));
        Assert.True(Directory.Exists(outsideDirectory));
    }

    [Fact]
    public async Task GetInterruptedAsync_ReturnsOnlyUnfinalizedStates()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));

        async Task<string> SeedAsync(RecordingState state)
        {
            var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
            await storage.SaveMetadataAsync(paths, CreateMetadata(paths.Id, state));
            return paths.Id;
        }

        var preparingId = await SeedAsync(RecordingState.Preparing);
        var recordingId = await SeedAsync(RecordingState.Recording);
        var stoppingId = await SeedAsync(RecordingState.Stopping);
        await SeedAsync(RecordingState.Completed);
        await SeedAsync(RecordingState.Error);
        await SeedAsync(RecordingState.Idle);

        var interrupted = await storage.GetInterruptedAsync();

        Assert.Equal(
            new[] { preparingId, recordingId, stoppingId }.OrderBy(id => id),
            interrupted.Select(item => item.Metadata.Id).OrderBy(id => id));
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
