using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Windows;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.Services;

public sealed class DesktopDialogService : IDesktopDialogService
{
    public string? ChooseAudioImport()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import audio or video",
            Filter = "Supported media (*.wav;*.mp3;*.mp4;*.m4a;*.mov;*.aac;*.wma;*.flac)|*.wav;*.mp3;*.mp4;*.m4a;*.mov;*.aac;*.wma;*.flac|Audio files (*.wav;*.mp3;*.m4a;*.aac;*.wma;*.flac)|*.wav;*.mp3;*.m4a;*.aac;*.wma;*.flac|Video files (*.mp4;*.mov)|*.mp4;*.mov",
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

    public void OpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{path}\"",
            UseShellExecute = true,
        });
    }

    public void RevealFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = true,
            });
            return;
        }

        var containing = Path.GetDirectoryName(path);
        if (containing is not null)
        {
            OpenFolder(containing);
        }
    }

    public bool ConfirmRecordingDelete(string recordingName) => MessageBox.Show(
        $"Delete ‘{recordingName}’?\n\nThis permanently removes source audio, mixed audio, transcript, and recording metadata. Downloaded Whisper models are not affected.",
        "Delete recording",
        MessageBoxButton.YesNo,
        MessageBoxImage.Warning,
        MessageBoxResult.No) == MessageBoxResult.Yes;

    public bool ConfirmVoiceDelete(string name) => MessageBox.Show(
        $"Forget the voice ‘{name}’?\n\nIts voice fingerprint is deleted, so new transcripts will no longer name this speaker automatically. Existing transcripts are not affected.",
        "Forget voice",
        MessageBoxButton.YesNo,
        MessageBoxImage.Warning,
        MessageBoxResult.No) == MessageBoxResult.Yes;

    public bool ConfirmTagDelete(string tag, int recordingCount) => MessageBox.Show(
        $"Delete the tag ‘{tag}’?\n\nIt will be removed from {recordingCount} recording(s). The recordings themselves are not affected.",
        "Delete tag",
        MessageBoxButton.YesNo,
        MessageBoxImage.Warning,
        MessageBoxResult.No) == MessageBoxResult.Yes;
}
