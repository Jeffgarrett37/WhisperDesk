using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.Services;

public interface IDesktopDialogService
{
    string? ChooseAudioImport();

    string? ChooseTranscriptExport(string suggestedBaseName, TranscriptExportFormat format);

    bool ConfirmRecordingDelete(string recordingName);

    /// <summary>Confirms removing <paramref name="tag"/> from <paramref name="recordingCount"/> recordings.</summary>
    bool ConfirmTagDelete(string tag, int recordingCount);

    /// <summary>Confirms forgetting the remembered voice <paramref name="name"/>.</summary>
    bool ConfirmVoiceDelete(string name);

    /// <summary>Opens <paramref name="path"/> (a directory) in the system file browser.</summary>
    void OpenFolder(string path);

    /// <summary>Opens the containing folder of <paramref name="path"/> with that file selected.</summary>
    void RevealFile(string path);
}
