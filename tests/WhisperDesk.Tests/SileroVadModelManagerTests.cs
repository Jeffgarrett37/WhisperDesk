using System.Net.Http;
using System.Text;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription.Speech;

namespace WhisperDesk.Tests;

public sealed class SileroVadModelManagerTests
{
    [Fact]
    public async Task DownloadAsync_HashMismatch_DeletesPartAndThrowsWithNoFileLeft()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var handler = new StubHttpMessageHandler();
        handler.EnqueueBytes(Encoding.UTF8.GetBytes("not the real silero vad model"));
        var manager = new SileroVadModelManager(new HttpClient(handler), paths);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => manager.DownloadAsync());

        Assert.Contains("SHA-256", exception.Message, StringComparison.Ordinal);
        Assert.False(manager.IsInstalled);
        var vadDirectory = Path.Combine(paths.ModelsDirectory, "vad");
        Assert.False(File.Exists(Path.Combine(vadDirectory, SileroVadModelManager.ModelFileName)));
        Assert.False(File.Exists(Path.Combine(vadDirectory, SileroVadModelManager.ModelFileName + ".part")));
    }

    [Fact]
    public async Task DownloadAsync_CancelledBeforeCompletion_LeavesNoFinalOrPartFile()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var handler = new StubHttpMessageHandler();
        handler.EnqueueBytes(Encoding.UTF8.GetBytes("some bytes"));
        var manager = new SileroVadModelManager(new HttpClient(handler), paths);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manager.DownloadAsync(cancellationToken: cts.Token));

        Assert.False(manager.IsInstalled);
        var vadDirectory = Path.Combine(paths.ModelsDirectory, "vad");
        Assert.False(File.Exists(Path.Combine(vadDirectory, SileroVadModelManager.ModelFileName)));
        Assert.False(File.Exists(Path.Combine(vadDirectory, SileroVadModelManager.ModelFileName + ".part")));
    }

    [Fact]
    public async Task DeleteAsync_RemovesModelAndStrayPartFile()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var vadDirectory = Path.Combine(paths.ModelsDirectory, "vad");
        Directory.CreateDirectory(vadDirectory);
        await File.WriteAllTextAsync(Path.Combine(vadDirectory, SileroVadModelManager.ModelFileName), "vad");
        await File.WriteAllTextAsync(Path.Combine(vadDirectory, SileroVadModelManager.ModelFileName + ".part"), "stray");

        var manager = new SileroVadModelManager(new HttpClient(new StubHttpMessageHandler()), paths);
        Assert.True(manager.IsInstalled);

        await manager.DeleteAsync();

        Assert.False(manager.IsInstalled);
        Assert.False(File.Exists(Path.Combine(vadDirectory, SileroVadModelManager.ModelFileName)));
        Assert.False(File.Exists(Path.Combine(vadDirectory, SileroVadModelManager.ModelFileName + ".part")));
    }

    [Fact]
    public void IsInstalled_FalseUntilFileIsPresent()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var vadDirectory = Path.Combine(paths.ModelsDirectory, "vad");
        Directory.CreateDirectory(vadDirectory);
        var manager = new SileroVadModelManager(new HttpClient(new StubHttpMessageHandler()), paths);
        Assert.False(manager.IsInstalled);

        File.WriteAllText(Path.Combine(vadDirectory, SileroVadModelManager.ModelFileName), "vad");
        Assert.True(manager.IsInstalled);
    }

    [Fact]
    public void ApproximateSizeBytes_IsThePinnedModelSize()
    {
        using var temporary = new TemporaryDirectory();
        var manager = new SileroVadModelManager(new HttpClient(new StubHttpMessageHandler()), new AppDataPaths(temporary.Path));

        Assert.Equal(SileroVadModelManager.ModelSizeBytes, manager.ApproximateSizeBytes);
    }

    [Fact]
    public void ModelPath_IsUnderVadModelsDirectory()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var manager = new SileroVadModelManager(new HttpClient(new StubHttpMessageHandler()), paths);

        var expected = Path.Combine(paths.ModelsDirectory, "vad", SileroVadModelManager.ModelFileName);
        Assert.Equal(expected, manager.ModelPath);
    }
}
