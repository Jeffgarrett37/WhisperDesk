using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription;

public sealed class TranscriptExporter : ITranscriptExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string GetExtension(TranscriptExportFormat format) => format switch
    {
        TranscriptExportFormat.Text => ".txt",
        TranscriptExportFormat.Markdown => ".md",
        TranscriptExportFormat.Srt => ".srt",
        TranscriptExportFormat.Vtt => ".vtt",
        TranscriptExportFormat.Json => ".json",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    public string Format(
        Transcript transcript,
        TranscriptExportFormat format,
        string recordingName,
        DateTimeOffset createdAt) => format switch
    {
        TranscriptExportFormat.Text => FormatText(transcript, includeTimestamps: true),
        TranscriptExportFormat.Markdown => FormatMarkdown(transcript, recordingName, createdAt),
        TranscriptExportFormat.Srt => FormatSrt(transcript),
        TranscriptExportFormat.Vtt => FormatVtt(transcript),
        TranscriptExportFormat.Json => JsonSerializer.Serialize(transcript, JsonOptions),
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    public async Task ExportAsync(
        Transcript transcript,
        TranscriptExportFormat format,
        string recordingName,
        DateTimeOffset createdAt,
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        var temporaryPath = destinationPath + ".tmp";
        await File.WriteAllTextAsync(
            temporaryPath,
            Format(transcript, format, recordingName, createdAt),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            cancellationToken).ConfigureAwait(false);
        File.Move(temporaryPath, destinationPath, overwrite: true);
    }

    public static string FormatText(Transcript transcript, bool includeTimestamps)
    {
        var builder = new StringBuilder();
        foreach (var segment in transcript.Segments)
        {
            if (includeTimestamps)
            {
                builder.Append('[').Append(FormatClock(segment.Start)).Append("] ");
            }

            builder.Append(segment.Source).Append(": ").AppendLine(segment.Text.Trim());
        }

        return builder.ToString().TrimEnd();
    }

    private static string FormatMarkdown(Transcript transcript, string recordingName, DateTimeOffset createdAt)
    {
        var builder = new StringBuilder()
            .Append("# ").AppendLine(recordingName)
            .AppendLine()
            .Append("- Recorded: ").AppendLine(createdAt.LocalDateTime.ToString("f", CultureInfo.CurrentCulture))
            .Append("- Duration: ").AppendLine(FormatClock(TimeSpan.FromMilliseconds(transcript.DurationMs)))
            .Append("- Model: ").AppendLine(transcript.Model.ToString())
            .Append("- Language: ").AppendLine(transcript.Language)
            .AppendLine()
            .AppendLine("## Transcript")
            .AppendLine();
        foreach (var segment in transcript.Segments)
        {
            builder.Append("**[")
                .Append(FormatClock(segment.Start))
                .Append("] ")
                .Append(segment.Source)
                .AppendLine("**")
                .AppendLine()
                .AppendLine(segment.Text.Trim())
                .AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    private static string FormatSrt(Transcript transcript)
    {
        var builder = new StringBuilder();
        for (var index = 0; index < transcript.Segments.Count; index++)
        {
            var segment = transcript.Segments[index];
            builder.AppendLine((index + 1).ToString(CultureInfo.InvariantCulture))
                .Append(FormatSubtitleTime(segment.Start, ','))
                .Append(" --> ")
                .AppendLine(FormatSubtitleTime(segment.End, ','))
                .Append(segment.Source)
                .Append(": ")
                .AppendLine(ToCueText(segment.Text))
                .AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    private static string FormatVtt(Transcript transcript)
    {
        var builder = new StringBuilder("WEBVTT")
            .AppendLine()
            .AppendLine();
        foreach (var segment in transcript.Segments)
        {
            builder.Append(FormatSubtitleTime(segment.Start, '.'))
                .Append(" --> ")
                .AppendLine(FormatSubtitleTime(segment.End, '.'))
                .Append(segment.Source)
                .Append(": ")
                .AppendLine(ToCueText(segment.Text))
                .AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    // A subtitle cue is delimited by a blank line and must not contain the "-->" sequence, so collapse
    // any embedded line breaks to spaces and neutralize a literal arrow before writing the cue body.
    private static string ToCueText(string text)
    {
        var singleLine = text.Trim().ReplaceLineEndings(" ");
        return singleLine.Contains("-->", StringComparison.Ordinal)
            ? singleLine.Replace("-->", "->", StringComparison.Ordinal)
            : singleLine;
    }

    private static string FormatClock(TimeSpan value) => string.Create(
        CultureInfo.InvariantCulture,
        $"{(int)value.TotalHours:00}:{value.Minutes:00}:{value.Seconds:00}");

    private static string FormatSubtitleTime(TimeSpan value, char separator) => string.Create(
        CultureInfo.InvariantCulture,
        $"{(int)value.TotalHours:00}:{value.Minutes:00}:{value.Seconds:00}{separator}{value.Milliseconds:000}");
}
