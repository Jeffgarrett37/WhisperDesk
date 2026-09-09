using Microsoft.Win32;
using System.Windows;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.Services;

public sealed class DesktopDialogService : IDesktopDialogService
{
    public string? ChooseAudioImport()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import audio",
            Filter = "Supported audio (*.wav;*.mp3)|*.wav;*.mp3|Wave audio (*.wav)|*.wav|MP3 audio (*.mp3)|*.mp3",
            Multiselect = false,
            CheckFileExists = true,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? ChooseTranscriptExport(string suggestedBaseName, TranscriptExportFormat format)
    {
        var (extension, filter) = format switch
        {
            TranscriptExportFormat.Text => (".txt", "Text document (*.txt)|*.txt"),
            TranscriptExportFormat.Markdown => (".md", "Markdown document (*.md)|*.md"),
            TranscriptExportFormat.Srt => (".srt", "SubRip subtitles (*.srt)|*.srt"),
            TranscriptExportFormat.Vtt => (".vtt", "WebVTT subtitles (*.vtt)|*.vtt"),
            TranscriptExportFormat.Json => (".json", "JSON document (*.json)|*.json"),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
        };
        var dialog = new SaveFileDialog
        {
            Title = "Export transcript",
            FileName = suggestedBaseName,
            DefaultExt = extension,
            Filter = filter,
            AddExtension = true,
            OverwritePrompt = true,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public bool ConfirmRecordingDelete(string recordingName) => MessageBox.Show(
        $"Delete ‘{recordingName}’?\n\nThis permanently removes source audio, mixed audio, transcript, and recording metadata. Downloaded Whisper models are not affected.",
        "Delete recording",
        MessageBoxButton.YesNo,
        MessageBoxImage.Warning,
        MessageBoxResult.No) == MessageBoxResult.Yes;
}
