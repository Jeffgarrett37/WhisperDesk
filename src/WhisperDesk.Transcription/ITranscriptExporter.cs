using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription;

public interface ITranscriptExporter
{
    string GetExtension(TranscriptExportFormat format);

    string Format(Transcript transcript, TranscriptExportFormat format, string recordingName, DateTimeOffset createdAt);

    Task ExportAsync(
        Transcript transcript,
        TranscriptExportFormat format,
        string recordingName,
        DateTimeOffset createdAt,
        string destinationPath,
        CancellationToken cancellationToken = default);
}
