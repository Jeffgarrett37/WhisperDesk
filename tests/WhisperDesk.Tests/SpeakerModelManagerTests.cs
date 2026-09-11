using System.Net.Http;
using System.Text;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription.Speakers;

namespace WhisperDesk.Tests;

public sealed class SpeakerModelManagerTests
{
    [Fact]
    public async Task DownloadAsync_HashMismatch_DeletesPartAndThrows()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var handler = new StubHttpMessageHandler();
        handler.EnqueueBytes(Encoding.UTF8.GetBytes("not the real segmentation model"));

        var manager = new SpeakerModelManager(new HttpClient(handler), paths);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => manager.DownloadAsync());

        Assert.Contains("SHA-256", exception.Message, StringComparison.Ordinal);
        Assert.False(manager.IsInstalled);
        var speakerDirectory = Path.Combine(paths.ModelsDirectory, "speaker");
        Assert.False(File.Exists(Path.Combine(speakerDirectory, SpeakerModelManager.SegmentationFileName)));
        Assert.False(File.Exists(Path.Combine(speakerDirectory, SpeakerModelManager.SegmentationFileName + ".part")));
    }

    [Fact]
    public async Task DownloadAsync_CancelledBeforeCompletion_LeavesNoFinalOrPartFile()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var handler = new StubHttpMessageHandler();
        handler.EnqueueBytes(Encoding.UTF8.GetBytes("some bytes"));
        var manager = new SpeakerModelManager(new HttpClient(handler), paths);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manager.DownloadAsync(cancellationToken: cts.Token));

        Assert.False(manager.IsInstalled);
        var speakerDirectory = Path.Combine(paths.ModelsDirectory, "speaker");
        Assert.False(File.Exists(Path.Combine(speakerDirectory, SpeakerModelManager.SegmentationFileName)));
        Assert.False(File.Exists(Path.Combine(speakerDirectory, SpeakerModelManager.SegmentationFileName + ".part")));
        Assert.False(File.Exists(Path.Combine(speakerDirectory, SpeakerModelManager.EmbeddingFileName + ".part")));
    }

    [Fact]
    public async Task DeleteAsync_RemovesBothModelsAndStrayPartFiles()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var speakerDirectory = Path.Combine(paths.ModelsDirectory, "speaker");
        Directory.CreateDirectory(speakerDirectory);
        await File.WriteAllTextAsync(Path.Combine(speakerDirectory, SpeakerModelManager.SegmentationFileName), "seg");
        await File.WriteAllTextAsync(Path.Combine(speakerDirectory, SpeakerModelManager.EmbeddingFileName), "emb");
        await File.WriteAllTextAsync(Path.Combine(speakerDirectory, SpeakerModelManager.EmbeddingFileName + ".part"), "stray");

        var manager = new SpeakerModelManager(new HttpClient(new StubHttpMessageHandler()), paths);
        Assert.True(manager.IsInstalled);

        await manager.DeleteAsync();

        Assert.False(manager.IsInstalled);
        Assert.False(File.Exists(Path.Combine(speakerDirectory, SpeakerModelManager.SegmentationFileName)));
        Assert.False(File.Exists(Path.Combine(speakerDirectory, SpeakerModelManager.EmbeddingFileName)));
        Assert.False(File.Exists(Path.Combine(speakerDirectory, SpeakerModelManager.EmbeddingFileName + ".part")));
    }

    [Fact]
    public void IsInstalled_FalseUntilBothFilesArePresent()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var speakerDirectory = Path.Combine(paths.ModelsDirectory, "speaker");
        Directory.CreateDirectory(speakerDirectory);
        var manager = new SpeakerModelManager(new HttpClient(new StubHttpMessageHandler()), paths);
        Assert.False(manager.IsInstalled);

        File.WriteAllText(Path.Combine(speakerDirectory, SpeakerModelManager.SegmentationFileName), "seg");
        Assert.False(manager.IsInstalled);

        File.WriteAllText(Path.Combine(speakerDirectory, SpeakerModelManager.EmbeddingFileName), "emb");
        Assert.True(manager.IsInstalled);
    }

    [Fact]
    public void ApproximateSizeBytes_IsTheSumOfBothPinnedModelSizes()
    {
        using var temporary = new TemporaryDirectory();
        var manager = new SpeakerModelManager(new HttpClient(new StubHttpMessageHandler()), new AppDataPaths(temporary.Path));

        Assert.Equal(SpeakerModelManager.SegmentationSizeBytes + SpeakerModelManager.EmbeddingSizeBytes, manager.ApproximateSizeBytes);
    }

    [Fact]
    public void ModelPaths_ThrowWhenModelsDirectoryIsNotAnsiRepresentable()
    {
        // U+65E5 ("day") has no representation in the Windows-125x ANSI code pages this test runs
        // under, reproducing the exact failure mode sherpa-onnx's LPStr marshalling would hit.
        var root = Path.Combine(Path.GetTempPath(), "WhisperDeskAnsiTest-日本", Guid.NewGuid().ToString("N"));
        var paths = new AppDataPaths(root);
        var manager = new SpeakerModelManager(new HttpClient(new StubHttpMessageHandler()), paths);

        Assert.Throws<InvalidOperationException>(() => manager.SegmentationModelPath);
        Assert.Throws<InvalidOperationException>(() => manager.EmbeddingModelPath);
    }
}
