using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.Services;

public interface IDesktopDialogService
{
    string? ChooseAudioImport();

    string? ChooseTranscriptExport(string suggestedBaseName, TranscriptExportFormat format);

    bool ConfirmRecordingDelete(string recordingName);

    /// <summary>Opens <paramref name="path"/> (a directory) in the system file browser.</summary>
    void OpenFolder(string path);

    /// <summary>Opens the containing folder of <paramref name="path"/> with that file selected.</summary>
    void RevealFile(string path);
}
