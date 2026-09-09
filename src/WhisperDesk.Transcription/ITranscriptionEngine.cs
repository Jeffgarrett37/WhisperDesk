using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription;

public interface ITranscriptionEngine
{
    Task<Transcript> TranscribeAsync(
        TranscriptionRequest request,
        IProgress<TranscriptionProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
