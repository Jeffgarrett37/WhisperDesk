using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Tests;

public sealed class ModelManagerTests
{
    [Fact]
    public async Task State_RecognizesAndDeletesOnlyCompletedModelFile()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        paths.EnsureCreated();
        var manager = new WhisperModelManager(paths);
        var modelPath = manager.GetModelPath(TranscriptionModel.SmallEn);
        await File.WriteAllBytesAsync(modelPath + ".part", [1, 2, 3]);

        Assert.False(manager.IsInstalled(TranscriptionModel.SmallEn));

        await File.WriteAllBytesAsync(modelPath, [1, 2, 3]);
        var descriptor = manager.GetModels().Single(item => item.Model == TranscriptionModel.SmallEn);
        Assert.True(manager.IsInstalled(TranscriptionModel.SmallEn));
        Assert.True(descriptor.IsInstalled);
        Assert.Equal(3, descriptor.FileSizeBytes);

        await manager.DeleteAsync(TranscriptionModel.SmallEn);
        Assert.False(File.Exists(modelPath));
        Assert.False(File.Exists(modelPath + ".part"));
    }

    [Fact]
    public void Catalog_UsesVerifiedStableModelSetAndRecommendedSmallEnglish()
    {
        using var temporary = new TemporaryDirectory();
        var manager = new WhisperModelManager(new AppDataPaths(temporary.Path));

        var models = manager.GetModels();

        Assert.Equal(
            [TranscriptionModel.TinyEn, TranscriptionModel.BaseEn, TranscriptionModel.SmallEn, TranscriptionModel.MediumEn, TranscriptionModel.LargeV3],
            models.Select(model => model.Model));
        Assert.Equal("Recommended", models.Single(model => model.Model == TranscriptionModel.SmallEn).Description);
    }
}
