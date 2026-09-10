using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Acceleration;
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
    public void Catalog_UsesVerifiedStableAndQuantizedModelSet()
    {
        using var temporary = new TemporaryDirectory();
        var manager = new WhisperModelManager(new AppDataPaths(temporary.Path));

        var models = manager.GetModels();

        Assert.Equal(
            [
                TranscriptionModel.TinyEn,
                TranscriptionModel.BaseEn,
                TranscriptionModel.SmallEn,
                TranscriptionModel.MediumEn,
                TranscriptionModel.MediumEnQ5_0,
                TranscriptionModel.LargeV3Turbo,
                TranscriptionModel.LargeV3TurboQ5_0,
                TranscriptionModel.LargeV3,
                TranscriptionModel.LargeV3Q5_0,
            ],
            models.Select(model => model.Model));
        Assert.All(models, model => Assert.True(model.ApproximateSizeBytes > 0));
        Assert.Equal(574_000_000, models.Single(model => model.Model == TranscriptionModel.LargeV3TurboQ5_0).ApproximateSizeBytes);
    }

    [Theory]
    [InlineData(ComputeBackend.Auto, TranscriptionModel.SmallEn)]
    [InlineData(ComputeBackend.Cpu, TranscriptionModel.SmallEn)]
    [InlineData(ComputeBackend.Vulkan, TranscriptionModel.LargeV3Turbo)]
    [InlineData(ComputeBackend.Cuda, TranscriptionModel.LargeV3Turbo)]
    public void Recommendation_UsesTurboForGpuAndSmallEnglishForCpu(
        ComputeBackend backend,
        TranscriptionModel expected)
    {
        using var temporary = new TemporaryDirectory();
        var manager = new WhisperModelManager(new AppDataPaths(temporary.Path));

        Assert.Equal(expected, manager.GetRecommendedModel(backend));
    }

    [Fact]
    public async Task Download_PartialPathDeleteFailureIsCaughtInsideCleanupBoundary()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        paths.EnsureCreated();
        var manager = new WhisperModelManager(paths);
        Directory.CreateDirectory(manager.GetModelPath(TranscriptionModel.TinyEn) + ".part");

        await Assert.ThrowsAnyAsync<Exception>(() => manager.DownloadAsync(TranscriptionModel.TinyEn));
    }
}
