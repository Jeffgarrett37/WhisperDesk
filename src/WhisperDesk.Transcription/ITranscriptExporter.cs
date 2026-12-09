using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription;

public interface ITranscriptExporter
{
    string GetExtension(TranscriptExportFormat format);

    string Format(Transcript transcript, TranscriptExportFormat format, string recordingName,
        DateTimeOffset createdAt,
        IReadOnlyList<RecordingMarker>? markers = null);

    Task ExportAsync(
        Transcript transcript,
        TranscriptExportFormat format,
        string recordingName,
        DateTimeOffset createdAt,
        string destinationPath,
        IReadOnlyList<RecordingMarker>? markers = null,
        CancellationToken cancellationToken = default);
}
