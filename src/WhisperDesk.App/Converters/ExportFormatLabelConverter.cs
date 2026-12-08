using System.Globalization;
using System.Windows.Data;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.Converters;

/// <summary>Friendly menu/combo text for a <see cref="TranscriptExportFormat"/>; the stored enum value is unchanged.</summary>
public sealed class ExportFormatLabelConverter : IValueConverter
{
    public static string Label(TranscriptExportFormat format) => format switch
    {
        TranscriptExportFormat.Text => "Plain text (.txt)",
        TranscriptExportFormat.Markdown => "Markdown (.md)",
        TranscriptExportFormat.Srt => "Subtitles (.srt)",
        TranscriptExportFormat.Vtt => "WebVTT (.vtt)",
        TranscriptExportFormat.Json => "JSON (.json)",
        _ => format.ToString(),
    };

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is TranscriptExportFormat format ? Label(format) : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
