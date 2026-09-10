using Whisper.net.LibraryLoader;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription.Acceleration;

namespace WhisperDesk.Tests;

public sealed class AccelerationManagerTests
{
    [Theory]
    [InlineData(1, 4)]
    [InlineData(12, 4)]
    [InlineData(20, 6)]
    [InlineData(24, 8)]
    [InlineData(96, 8)]
    public void ResolveThreadCount_AutoUsesBoundedThirdOfLogicalProcessors(int processors, int expected)
    {
        Assert.Equal(expected, WhisperAccelerationManager.ResolveThreadCount(0, processors));
    }

    [Fact]
    public void ResolveThreadCount_ExplicitOverrideWins()
    {
        Assert.Equal(3, WhisperAccelerationManager.ResolveThreadCount(3, 96));
    }

    [Theory]
    [InlineData(ComputeBackend.Auto, RuntimeLibrary.Cuda, RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu)]
    [InlineData(ComputeBackend.Cuda, RuntimeLibrary.Cuda, RuntimeLibrary.Cpu)]
    [InlineData(ComputeBackend.Vulkan, RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu)]
    [InlineData(ComputeBackend.Cpu, RuntimeLibrary.Cpu)]
    public void ResolveLibraryOrder_MatchesBackendPreference(
        ComputeBackend backend,
        params RuntimeLibrary[] expected)
    {
        using var temporary = new TemporaryDirectory();
        var manager = new WhisperAccelerationManager(new AppDataPaths(temporary.Path));

        Assert.Equal(expected, manager.ResolveLibraryOrder(backend));
    }

    [Theory]
    [InlineData("ggml_vulkan: Found 2 Vulkan devices:")]
    [InlineData("ggml_cuda: found 1 CUDA device")]
    [InlineData("whisper_backend_init: using CUDA")]
    [InlineData("whisper_model_load: load time = 120 ms")]
    public void NativeLogBridge_ForwardsOnlyBackendAndDeviceLines(string line)
    {
        Assert.True(WhisperNativeLogBridge.ShouldForward(line));
    }

    [Theory]
    [InlineData("whisper_print_segment_callback: this device is useful")]
    [InlineData("decoded transcript text")]
    [InlineData("system_info: n_threads = 6")]
    public void NativeLogBridge_RejectsPotentialTranscriptLines(string line)
    {
        Assert.False(WhisperNativeLogBridge.ShouldForward(line));
    }
}
