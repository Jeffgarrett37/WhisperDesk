using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using WhisperDesk.Core.Models;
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
        DateTimeOffset createdAt,
        IReadOnlyList<RecordingMarker>? markers = null) => format switch
    {
        TranscriptExportFormat.Text => FormatText(transcript, includeTimestamps: true),
        TranscriptExportFormat.Markdown => FormatMarkdown(transcript, recordingName, createdAt, markers),
        TranscriptExportFormat.Srt => FormatSrt(transcript),
        TranscriptExportFormat.Vtt => FormatVtt(transcript),
        TranscriptExportFormat.Json => FormatJson(transcript, markers),
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    public async Task ExportAsync(
        Transcript transcript,
        TranscriptExportFormat format,
        string recordingName,
        DateTimeOffset createdAt,
        string destinationPath,
        IReadOnlyList<RecordingMarker>? markers = null,
        CancellationToken cancellationToken = default)
    {
        var temporaryPath = destinationPath + ".tmp";
        await File.WriteAllTextAsync(
            temporaryPath,
            Format(transcript, format, recordingName, createdAt, markers),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            cancellationToken).ConfigureAwait(false);
        File.Move(temporaryPath, destinationPath, overwrite: true);
    }

    /// <summary>
    /// One paragraph per <see cref="SpeakerTurn"/> (consecutive same-speaker segments collapsed),
    /// matching the Speaker view and the copy commands exactly since all three read through
    /// <see cref="TranscriptSpeakers.GroupIntoTurns"/>.
    /// </summary>
    public static string FormatText(Transcript transcript, bool includeTimestamps)
    {
        var builder = new StringBuilder();
        foreach (var turn in TranscriptSpeakers.GroupIntoTurns(transcript))
        {
            if (includeTimestamps)
            {
                builder.Append('[').Append(FormatClock(turn.Start)).Append("] ");
            }

            builder.Append(turn.SpeakerName).Append(": ").AppendLine(turn.Text);
            builder.AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    // The JSON export is the transcript plus, when the recording has markers, a "markers" array of
    // { offsetMs, label }. A recording without markers exports exactly as before.
    private static string FormatJson(Transcript transcript, IReadOnlyList<RecordingMarker>? markers)
    {
        if (markers is null || markers.Count == 0)
        {
            return JsonSerializer.Serialize(transcript, JsonOptions);
        }

        var node = JsonSerializer.SerializeToNode(transcript, JsonOptions)!.AsObject();
        node["markers"] = JsonSerializer.SerializeToNode(markers, JsonOptions);
        return node.ToJsonString(JsonOptions);
    }

    private static string FormatMarkdown(
        Transcript transcript,
        string recordingName,
        DateTimeOffset createdAt,
        IReadOnlyList<RecordingMarker>? markers)
    {
        var turns = TranscriptSpeakers.GroupIntoTurns(transcript);
        var speakerNames = transcript.Speakers.Count > 0
            ? transcript.Speakers.Select(speaker => speaker.Name).ToArray()
            : turns.Select(turn => turn.SpeakerName).Distinct(StringComparer.Ordinal).ToArray();

        var builder = new StringBuilder()
            .Append("# ").AppendLine(recordingName)
            .AppendLine()
            .Append("- Recorded: ").AppendLine(createdAt.LocalDateTime.ToString("f", CultureInfo.CurrentCulture))
            .Append("- Duration: ").AppendLine(FormatClock(TimeSpan.FromMilliseconds(transcript.DurationMs)))
            .Append("- Model: ").AppendLine(transcript.Model.ToString())
            .Append("- Language: ").AppendLine(transcript.Language);
        if (speakerNames.Length > 0)
        {
            builder.Append("- Speakers: ").AppendLine(string.Join(", ", speakerNames));
        }

        if (markers is { Count: > 0 })
        {
            builder.AppendLine()
                .AppendLine("## Markers")
                .AppendLine();
            foreach (var marker in markers.OrderBy(marker => marker.OffsetMs))
            {
                builder.Append("- [")
                    .Append(FormatClock(TimeSpan.FromMilliseconds(marker.OffsetMs)))
                    .Append(']');
                if (!string.IsNullOrWhiteSpace(marker.Label))
                {
                    builder.Append(' ').Append(marker.Label.Trim().ReplaceLineEndings(" "));
                }

                builder.AppendLine();
            }
        }

        builder.AppendLine()
            .AppendLine("## Transcript")
            .AppendLine();
        foreach (var turn in turns)
        {
            builder.Append("**[")
                .Append(FormatClock(turn.Start))
                .Append("] ")
                .Append(turn.SpeakerName)
                .AppendLine("**")
                .AppendLine()
                .AppendLine(turn.Text)
                .AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    // SRT/VTT stay per-segment (short subtitle cues need per-segment timing, unlike the
    // turn-grouped paragraphs above), but the cue is still prefixed with the speaker's name.
    // A segment whose text an edit emptied (a redaction, or a paragraph edit that merged its words
    // into the previous segment) is skipped rather than exported as a speaker-labelled blank cue;
    // this matches the text/Markdown formats, which drop blank segments inside GroupIntoTurns.
    private static string FormatSrt(Transcript transcript)
    {
        var builder = new StringBuilder();
        var number = 0;
        foreach (var segment in transcript.Segments)
        {
            if (string.IsNullOrWhiteSpace(segment.Text))
            {
                continue;
            }

            builder.AppendLine((++number).ToString(CultureInfo.InvariantCulture))
                .Append(FormatSubtitleTime(segment.Start, ','))
                .Append(" --> ")
                .AppendLine(FormatSubtitleTime(segment.End, ','))
                .Append(ResolveSegmentSpeakerName(transcript, segment))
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
            if (string.IsNullOrWhiteSpace(segment.Text))
            {
                continue;
            }

            builder.Append(FormatSubtitleTime(segment.Start, '.'))
                .Append(" --> ")
                .AppendLine(FormatSubtitleTime(segment.End, '.'))
                .Append(ResolveSegmentSpeakerName(transcript, segment))
                .Append(": ")
                .AppendLine(ToCueText(segment.Text))
                .AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>A segment's speaker name if it resolves, falling back to the source enum name so v1 transcripts (no <see cref="Transcript.Speakers"/> yet) still export sensibly.</summary>
    private static string ResolveSegmentSpeakerName(Transcript transcript, TranscriptSegment segment)
    {
        var speaker = transcript.Speakers.FirstOrDefault(candidate => candidate.Id == segment.SpeakerId);
        return speaker?.Name ?? segment.Source.ToString();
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
