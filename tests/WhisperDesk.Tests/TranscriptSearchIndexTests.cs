using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Search;

namespace WhisperDesk.Tests;

public sealed class TranscriptSearchIndexTests
{
    [Fact]
    public async Task RefreshAsync_IndexesOnlyRecordingsWithTranscript()
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();
        var index = new TranscriptSearchIndex(repository, NullLogger<TranscriptSearchIndex>.Instance);

        var withTranscript = CreateItem(temporary.Path, "rec-1");
        var withoutTranscript = CreateItem(temporary.Path, "rec-2");
        Directory.CreateDirectory(withTranscript.DirectoryPath);
        Directory.CreateDirectory(withoutTranscript.DirectoryPath);
        await repository.SaveAsync(withTranscript.DirectoryPath, CreateTranscript(withTranscript.Metadata.Id, "Hello world"));

        await index.RefreshAsync([withTranscript, withoutTranscript]);
        var hits = index.Search("hello");

        Assert.Single(hits);
        Assert.Equal(withTranscript.Metadata.Id, hits[0].RecordingId);
    }

    [Fact]
    public async Task Search_MatchesEditedTextNotOriginalText()
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();
        var index = new TranscriptSearchIndex(repository, NullLogger<TranscriptSearchIndex>.Instance);
        var recording = CreateItem(temporary.Path, "rec-1");
        Directory.CreateDirectory(recording.DirectoryPath);
        var transcript = CreateTranscript(recording.Metadata.Id, "original text");
        transcript.Segments[0].Text = "edited text";
        await repository.SaveAsync(recording.DirectoryPath, transcript);

        await index.RefreshAsync([recording]);

        Assert.Single(index.Search("edited"));
        Assert.Empty(index.Search("original"));
    }

    [Fact]
    public async Task RefreshAsync_RewrittenTranscript_IsPickedUpOnNextRefresh()
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();
        var index = new TranscriptSearchIndex(repository, NullLogger<TranscriptSearchIndex>.Instance);
        var recording = CreateItem(temporary.Path, "rec-1");
        Directory.CreateDirectory(recording.DirectoryPath);
        await repository.SaveAsync(recording.DirectoryPath, CreateTranscript(recording.Metadata.Id, "first version"));
        await index.RefreshAsync([recording]);
        Assert.Single(index.Search("first"));

        await repository.SaveAsync(recording.DirectoryPath, CreateTranscript(recording.Metadata.Id, "second version now"));
        // The fingerprint is (LastWriteTimeUtc, Length): the new text is also a different length,
        // but explicitly push the write time forward too so the test does not depend on the
        // filesystem's timestamp granularity being fine enough to differ within this test's runtime.
        var transcriptPath = Path.Combine(recording.DirectoryPath, "transcript.json");
        File.SetLastWriteTimeUtc(transcriptPath, DateTime.UtcNow.AddMinutes(5));

        await index.RefreshAsync([recording]);

        Assert.Empty(index.Search("first"));
        Assert.Single(index.Search("second"));
    }

    [Fact]
    public async Task RefreshAsync_RecordingMissingFromNextRefresh_IsDropped()
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();
        var index = new TranscriptSearchIndex(repository, NullLogger<TranscriptSearchIndex>.Instance);
        var recording = CreateItem(temporary.Path, "rec-1");
        Directory.CreateDirectory(recording.DirectoryPath);
        await repository.SaveAsync(recording.DirectoryPath, CreateTranscript(recording.Metadata.Id, "hello world"));
        await index.RefreshAsync([recording]);
        Assert.Single(index.Search("hello"));

        await index.RefreshAsync([]);

        Assert.Empty(index.Search("hello"));
    }

    [Fact]
    public async Task RefreshAsync_CorruptTranscript_IsSkippedWithoutThrowing()
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();
        var index = new TranscriptSearchIndex(repository, NullLogger<TranscriptSearchIndex>.Instance);
        var recording = CreateItem(temporary.Path, "rec-1");
        Directory.CreateDirectory(recording.DirectoryPath);
        await File.WriteAllTextAsync(Path.Combine(recording.DirectoryPath, "transcript.json"), "{ not json");

        await index.RefreshAsync([recording]);

        Assert.Empty(index.Search("anything"));
    }

    [Fact]
    public async Task RefreshRecordingAsync_UpdatesSingleEntry()
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();
        var index = new TranscriptSearchIndex(repository, NullLogger<TranscriptSearchIndex>.Instance);
        var recording = CreateItem(temporary.Path, "rec-1");
        Directory.CreateDirectory(recording.DirectoryPath);
        await repository.SaveAsync(recording.DirectoryPath, CreateTranscript(recording.Metadata.Id, "hello world"));

        await index.RefreshRecordingAsync(recording);

        Assert.Single(index.Search("hello"));
    }

    [Fact]
    public async Task IsReady_FlipsAfterFirstRefreshAsync()
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();
        var index = new TranscriptSearchIndex(repository, NullLogger<TranscriptSearchIndex>.Instance);

        Assert.False(index.IsReady);

        await index.RefreshAsync([]);

        Assert.True(index.IsReady);
    }

    private static RecordingCatalogItem CreateItem(string root, string id) => new(
        Path.Combine(root, id),
        new RecordingMetadata
        {
            Id = id,
            CreatedAt = DateTimeOffset.Now,
            State = RecordingState.Completed,
            Microphone = new MicrophoneMetadata { Enabled = true },
            ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
        });

    private static Transcript CreateTranscript(string recordingId, string text)
    {
        var transcript = new Transcript
        {
            RecordingId = recordingId,
            GeneratedAt = DateTimeOffset.Now,
            Language = "en",
        };
        transcript.Segments.Add(new TranscriptSegment
        {
            Id = "seg-1",
            Source = TranscriptSource.You,
            Start = TimeSpan.Zero,
            End = TimeSpan.FromSeconds(2),
            OriginalText = text,
            Text = text,
        });
        return transcript;
    }
}
