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
}
