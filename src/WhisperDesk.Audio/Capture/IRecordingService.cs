using WhisperDesk.Audio.Models;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Capture;

public interface IRecordingService : IAsyncDisposable
{
    RecordingProgress Progress { get; }

    RecordingCatalogItem? LastRecording { get; }

    Task StartAsync(RecordingRequest request, CancellationToken cancellationToken = default);

    Task<RecordingCatalogItem?> StopAsync(CancellationToken cancellationToken = default);

    void Reset();
}
