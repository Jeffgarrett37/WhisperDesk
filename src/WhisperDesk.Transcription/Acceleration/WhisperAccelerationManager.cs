using System.Diagnostics;
using System.Runtime.InteropServices;
using Whisper.net;
using Whisper.net.LibraryLoader;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Transcription.Acceleration;

public sealed class WhisperAccelerationManager(AppDataPaths paths) : IAccelerationManager
{
    private int configured;

    public ComputeBackend SelectedBackend { get; private set; } = ComputeBackend.Auto;

    public AccelerationCapabilities Probe()
    {
        var vulkanPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32",
            "vulkan-1.dll");
        var vulkanAvailable = File.Exists(vulkanPath);
        var vulkanVersion = vulkanAvailable
            ? FileVersionInfo.GetVersionInfo(vulkanPath).FileVersion
            : null;
        var cudaAvailable = NativeLibrary.TryLoad("cudart64_13", out var cudaHandle);
        if (cudaAvailable)
        {
            NativeLibrary.Free(cudaHandle);
        }

        var cudaDirectory = GetCudaRuntimeDirectory(paths);
        var cudaPackInstalled = RequiredCudaFiles.All(file => File.Exists(Path.Combine(cudaDirectory, file)));
        var runtimeInfo = RuntimeOptions.LoadedLibrary is null
            ? "Whisper runtime has not loaded yet."
            : WhisperFactory.GetRuntimeInfo() ?? "Whisper runtime did not report details.";

        var effectiveBackend = RuntimeOptions.LoadedLibrary switch
        {
            RuntimeLibrary.Cuda or RuntimeLibrary.Cuda12 => ComputeBackend.Cuda,
            RuntimeLibrary.Vulkan => ComputeBackend.Vulkan,
            RuntimeLibrary.Cpu or RuntimeLibrary.CpuNoAvx => ComputeBackend.Cpu,
            _ when SelectedBackend == ComputeBackend.Auto && cudaAvailable && cudaPackInstalled => ComputeBackend.Cuda,
            _ when SelectedBackend == ComputeBackend.Auto && vulkanAvailable => ComputeBackend.Vulkan,
            _ when SelectedBackend == ComputeBackend.Cuda && !cudaAvailable => ComputeBackend.Cpu,
            _ => SelectedBackend,
        };

        return new AccelerationCapabilities(
            vulkanAvailable,
            vulkanVersion,
            cudaAvailable,
            cudaPackInstalled,
            effectiveBackend,
            runtimeInfo,
            null);
    }

    public void Configure(ComputeBackend preference)
    {
        if (Interlocked.Exchange(ref configured, 1) != 0)
        {
            throw new InvalidOperationException("Whisper acceleration can only be configured once per process.");
        }

        SelectedBackend = preference;
        var cudaDirectory = GetCudaRuntimeDirectory(paths);
        if (RequiredCudaFiles.All(file => File.Exists(Path.Combine(cudaDirectory, file))))
        {
            RuntimeOptions.LibraryPath = Path.Combine(paths.RootDirectory, "Runtimes", "whisper.dll");
        }

        RuntimeOptions.RuntimeLibraryOrder = [.. ResolveLibraryOrder(preference)];
    }

    public int ResolveThreadCount(int configured) =>
        ResolveThreadCount(configured, Environment.ProcessorCount);

    public IReadOnlyList<RuntimeLibrary> ResolveLibraryOrder(ComputeBackend preference) =>
        preference switch
        {
            ComputeBackend.Auto => [RuntimeLibrary.Cuda, RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu],
            ComputeBackend.Cuda => [RuntimeLibrary.Cuda, RuntimeLibrary.Cpu],
            ComputeBackend.Vulkan => [RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu],
            ComputeBackend.Cpu => [RuntimeLibrary.Cpu],
            _ => throw new ArgumentOutOfRangeException(nameof(preference)),
        };

    public static int ResolveThreadCount(int configuredThreadCount, int processorCount) =>
        configuredThreadCount > 0
            ? configuredThreadCount
            : Math.Clamp(processorCount / 3, 4, 8);

    private static string GetCudaRuntimeDirectory(AppDataPaths paths) =>
        Path.Combine(paths.RootDirectory, "Runtimes", "runtimes", "cuda", "win-x64");

    private static readonly string[] RequiredCudaFiles =
    [
        "whisper.dll",
        "ggml-whisper.dll",
        "ggml-base-whisper.dll",
        "ggml-cpu-whisper.dll",
        "ggml-cuda-whisper.dll",
    ];
}
