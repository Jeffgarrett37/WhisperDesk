using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription;

public interface ITranscriptRepository
{
    Task SaveAsync(string recordingDirectory, Transcript transcript, CancellationToken cancellationToken = default);

    Task<Transcript?> TryLoadAsync(string recordingDirectory, CancellationToken cancellationToken = default);

    Task<TranscriptStatus?> TryGetStatusAsync(string recordingDirectory, CancellationToken cancellationToken = default);
}
