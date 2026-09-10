using Whisper.net.LibraryLoader;

namespace WhisperDesk.Transcription.Acceleration;

public interface IAccelerationManager
{
    ComputeBackend SelectedBackend { get; }

    AccelerationCapabilities Probe();

    void Configure(ComputeBackend preference);

    int ResolveThreadCount(int configured);

    IReadOnlyList<RuntimeLibrary> ResolveLibraryOrder(ComputeBackend preference);
}
