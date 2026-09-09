using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.Services;

public interface IDesktopDialogService
{
    string? ChooseAudioImport();

    string? ChooseTranscriptExport(string suggestedBaseName, TranscriptExportFormat format);

    bool ConfirmRecordingDelete(string recordingName);
}
