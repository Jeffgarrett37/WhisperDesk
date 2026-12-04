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

    [Theory]
    [InlineData("ggml_vulkan: 0 = AMD Radeon(TM) 860M Graphics (AMD proprietary driver) | uma: 1 | fp16: 1 | bf16: 1 | warp size: 64 | shared memory: 32768 | int dot: 1 | matrix cores: KHR_coopmat", "AMD Radeon(TM) 860M Graphics (AMD proprietary driver)")]
    [InlineData("ggml_cuda_init: Device 0: NVIDIA GeForce RTX 4090, compute capability 8.9, VMM: yes", "NVIDIA GeForce RTX 4090")]
    public void NativeLogBridge_ParsesTheGpuNameFromDeviceZeroLines(string line, string expected)
    {
        Assert.Equal(expected, WhisperNativeLogBridge.TryParseDeviceName(line));
    }

    [Theory]
    [InlineData("ggml_vulkan: Found 1 Vulkan devices:")]
    [InlineData("ggml_cuda_init: found 1 CUDA devices:")]
    [InlineData("ggml_vulkan: 1 = Second GPU | uma: 0")]
    [InlineData("whisper_model_load: load time = 120 ms")]
    public void NativeLogBridge_IgnoresLinesThatDoNotNameDeviceZero(string line)
    {
        Assert.Null(WhisperNativeLogBridge.TryParseDeviceName(line));
    }
}
