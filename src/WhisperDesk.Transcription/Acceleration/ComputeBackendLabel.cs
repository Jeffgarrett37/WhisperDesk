using Whisper.net.LibraryLoader;

namespace WhisperDesk.Transcription.Acceleration;

/// <summary>The short backend name stored in <c>transcript.json</c> and shown in the transcription status chip.</summary>
public static class ComputeBackendLabel
{
    /// <summary>
    /// "CUDA", "Vulkan" or "CPU" for the Whisper native library that is actually loaded; null when none is
    /// loaded (nothing to report).
    /// </summary>
    public static string? From(RuntimeLibrary? loaded) => loaded switch
    {
        RuntimeLibrary.Cuda or RuntimeLibrary.Cuda12 => "CUDA",
        RuntimeLibrary.Vulkan => "Vulkan",
        RuntimeLibrary.Cpu or RuntimeLibrary.CpuNoAvx => "CPU",
        _ => null,
    };
}
