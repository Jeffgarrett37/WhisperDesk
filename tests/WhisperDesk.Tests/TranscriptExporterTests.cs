using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Tests;

public sealed class TranscriptExporterTests
{
    [Fact]
    public void AllFormats_PreserveSpeakerTextAndTiming()
    {
        var transcript = new Transcript
        {
            RecordingId = "recording",
            GeneratedAt = new DateTimeOffset(2026, 9, 9, 12, 0, 0, TimeSpan.Zero),
            Model = TranscriptionModel.SmallEn,
            Language = "en",
            DurationMs = 10_000,
            Segments =
            [
                new TranscriptSegment
                {
                    Id = "one",
                    Source = TranscriptSource.You,
                    Start = TimeSpan.FromSeconds(3.25),
                    End = TimeSpan.FromSeconds(5.5),
                    OriginalText = "Hello",
                    Text = "Hello",
                },
            ],
        };
        var exporter = new TranscriptExporter();

        Assert.Contains("[00:00:03] You: Hello", exporter.Format(transcript, TranscriptExportFormat.Text, "Demo", transcript.GeneratedAt));
        Assert.Contains("# Demo", exporter.Format(transcript, TranscriptExportFormat.Markdown, "Demo", transcript.GeneratedAt));
        Assert.Contains("00:00:03,250 --> 00:00:05,500", exporter.Format(transcript, TranscriptExportFormat.Srt, "Demo", transcript.GeneratedAt));
        Assert.StartsWith("WEBVTT", exporter.Format(transcript, TranscriptExportFormat.Vtt, "Demo", transcript.GeneratedAt));
        Assert.Contains("\"originalText\": \"Hello\"", exporter.Format(transcript, TranscriptExportFormat.Json, "Demo", transcript.GeneratedAt));
    }

    [Fact]
    public void FormatText_CollapsesConsecutiveSameSpeakerSegmentsIntoOneParagraphPerSpeaker()
    {
        var transcript = new Transcript
        {
            RecordingId = "recording",
            GeneratedAt = DateTimeOffset.UnixEpoch,
            Model = TranscriptionModel.SmallEn,
            Language = "en",
            DurationMs = 6_000,
            Speakers =
            [
                new TranscriptSpeaker { Id = "you", Name = "You", Source = TranscriptSource.You },
                new TranscriptSpeaker { Id = "computer-1", Name = "Alice", Source = TranscriptSource.Computer },
            ],
            Segments =
            [
                Segment("a", TranscriptSource.You, 0, 1, "you", "Hi"),
                Segment("b", TranscriptSource.Computer, 1, 2, "computer-1", "Hello"),
                Segment("c", TranscriptSource.Computer, 2, 3, "computer-1", "there"),
            ],
        };
        var exporter = new TranscriptExporter();

        var text = exporter.Format(transcript, TranscriptExportFormat.Text, "Demo", transcript.GeneratedAt);
        var markdown = exporter.Format(transcript, TranscriptExportFormat.Markdown, "Demo", transcript.GeneratedAt);

        Assert.Contains("You: Hi", text);
        Assert.Contains("Alice: Hello there", text); // the two consecutive Alice segments collapse into one paragraph.
        Assert.DoesNotContain("Alice: Hello\n", text);
        Assert.Contains("- Speakers: You, Alice", markdown);
        Assert.Contains("**[00:00:01] Alice**", markdown);
    }

    [Fact]
    public void SubtitleFormats_UseSpeakerNameNotSourceEnum()
    {
        var transcript = new Transcript
        {
            RecordingId = "recording",
            GeneratedAt = DateTimeOffset.UnixEpoch,
            Model = TranscriptionModel.SmallEn,
            Language = "en",
            DurationMs = 2_000,
            Speakers = [new TranscriptSpeaker { Id = "computer-1", Name = "Alice", Source = TranscriptSource.Computer }],
            Segments = [Segment("a", TranscriptSource.Computer, 0, 1, "computer-1", "Hello")],
        };
        var exporter = new TranscriptExporter();

        Assert.Contains("Alice: Hello", exporter.Format(transcript, TranscriptExportFormat.Srt, "Demo", transcript.GeneratedAt));
        Assert.Contains("Alice: Hello", exporter.Format(transcript, TranscriptExportFormat.Vtt, "Demo", transcript.GeneratedAt));
    }

    [Fact]
    public void V1StyleTranscriptWithNoSpeakers_StillExportsWithSourceNames()
    {
        var transcript = new Transcript
        {
            SchemaVersion = 1,
            RecordingId = "recording",
            GeneratedAt = DateTimeOffset.UnixEpoch,
            Model = TranscriptionModel.SmallEn,
            Language = "en",
            DurationMs = 2_000,
            Segments = [Segment("a", TranscriptSource.Computer, 0, 1, null, "Hello")],
        };
        var exporter = new TranscriptExporter();

        Assert.Contains("Computer: Hello", exporter.Format(transcript, TranscriptExportFormat.Text, "Demo", transcript.GeneratedAt));
        Assert.Contains("Computer: Hello", exporter.Format(transcript, TranscriptExportFormat.Srt, "Demo", transcript.GeneratedAt));
    }

    private static TranscriptSegment Segment(string id, TranscriptSource source, double startSeconds, double endSeconds, string? speakerId, string text) => new()
    {
        Id = id,
        Source = source,
        Start = TimeSpan.FromSeconds(startSeconds),
        End = TimeSpan.FromSeconds(endSeconds),
        OriginalText = text,
        Text = text,
        SpeakerId = speakerId,
    };

    [Theory]
    [InlineData(TranscriptExportFormat.Srt)]
    [InlineData(TranscriptExportFormat.Vtt)]
    public void SubtitleFormats_CollapseEmbeddedLineBreaksAndArrowsInCueText(TranscriptExportFormat format)
    {
        var transcript = new Transcript
        {
            RecordingId = "recording",
            GeneratedAt = DateTimeOffset.UnixEpoch,
            Model = TranscriptionModel.SmallEn,
            Language = "en",
            DurationMs = 4_000,
            Segments =
            [
                new TranscriptSegment
                {
                    Id = "one",
                    Source = TranscriptSource.You,
                    Start = TimeSpan.FromSeconds(1),
                    End = TimeSpan.FromSeconds(3),
                    OriginalText = "line one\nline two --> still here",
                    Text = "line one\nline two --> still here",
                },
            ],
        };

        var output = new TranscriptExporter().Format(transcript, format, "Demo", transcript.GeneratedAt);
        var cueLine = output.Split('\n').Select(line => line.TrimEnd('\r')).Single(line => line.StartsWith("You: ", StringComparison.Ordinal));

        Assert.Equal("You: line one line two -> still here", cueLine);
    }

    /// <summary>
    /// A segment a redaction (or a reading-view paragraph edit) emptied must not be exported as a
    /// speaker-labelled blank cue, and SRT cue numbering must stay contiguous once one is skipped.
    /// </summary>
    [Fact]
    public void SubtitleFormats_SkipSegmentsWhoseTextAnEditEmptied()
    {
        var transcript = new Transcript
        {
            RecordingId = "recording",
            GeneratedAt = DateTimeOffset.UnixEpoch,
            Model = TranscriptionModel.SmallEn,
            Language = "en",
            DurationMs = 6_000,
            Segments =
            [
                Segment("a", TranscriptSource.You, 0, 1, null, "kept one"),
                Segment("b", TranscriptSource.You, 1, 2, null, "   "),
                Segment("c", TranscriptSource.You, 2, 3, null, "kept two"),
            ],
        };
        var exporter = new TranscriptExporter();

        var srt = exporter.Format(transcript, TranscriptExportFormat.Srt, "Demo", transcript.GeneratedAt);
        var vtt = exporter.Format(transcript, TranscriptExportFormat.Vtt, "Demo", transcript.GeneratedAt);

        Assert.Equal(2, srt.Split("You: ").Length - 1);
        Assert.Contains("1\r\n00:00:00,000 --> 00:00:01,000\r\nYou: kept one", srt.ReplaceLineEndings("\r\n"), StringComparison.Ordinal);
        Assert.Contains("2\r\n00:00:02,000 --> 00:00:03,000\r\nYou: kept two", srt.ReplaceLineEndings("\r\n"), StringComparison.Ordinal);
        Assert.DoesNotContain("00:00:01,000 --> 00:00:02,000", srt, StringComparison.Ordinal);
        Assert.Equal(2, vtt.Split("You: ").Length - 1);
        Assert.DoesNotContain("00:00:01.000 --> 00:00:02.000", vtt, StringComparison.Ordinal);
    }
}
