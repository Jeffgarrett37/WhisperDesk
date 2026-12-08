using System.Collections.Specialized;
using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.App.Services;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Tests;

public sealed class TranscriptionViewModelTests
{
    [Fact]
    public async Task Search_MarksMatchingSegmentsAndReportsCount()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();

        fixture.ViewModel.SearchText = "Kenobi";

        Assert.Equal("1 match", fixture.ViewModel.SearchStatus);
        Assert.True(fixture.ViewModel.Segments.Single(segment => segment.Text.Contains("Kenobi")).IsMatch);
        Assert.False(fixture.ViewModel.Segments.Single(segment => segment.Text.Contains("Hello")).IsMatch);
    }

    [Fact]
    public async Task Search_NextAndPreviousResult_WrapAround()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        fixture.ViewModel.SearchText = "e";
        Assert.True(fixture.ViewModel.HasSearchResults);
        var first = fixture.ViewModel.SelectedTranscriptSegment;

        fixture.ViewModel.NextSearchResultCommand.Execute(null);
        var second = fixture.ViewModel.SelectedTranscriptSegment;
        Assert.NotEqual(first, second);

        fixture.ViewModel.NextSearchResultCommand.Execute(null);
        Assert.Equal(first, fixture.ViewModel.SelectedTranscriptSegment);

        fixture.ViewModel.PreviousSearchResultCommand.Execute(null);
        Assert.Equal(second, fixture.ViewModel.SelectedTranscriptSegment);
    }

    [Fact]
    public async Task EditingSegment_SetsHasEditAndSaveTranscriptPersistsEditedFlag()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        var segment = fixture.ViewModel.Segments[0];

        segment.Text = "Edited text";
        Assert.True(segment.HasEdit);

        await fixture.ViewModel.SaveTranscriptCommand.ExecuteAsync(null);

        var reloaded = await fixture.TranscriptRepository.TryLoadAsync(fixture.Recording.DirectoryPath);
        Assert.NotNull(reloaded);
        Assert.True(reloaded.Edited);
        Assert.Equal("Edited text", reloaded.Segments[0].Text);
    }

    /// <summary>
    /// The reading (Speakers) view edits a whole paragraph, which the stub transcript builds from two
    /// same-speaker segments. The edit must land on the segment that actually held the changed words,
    /// leaving the other segment, every segment's OriginalText, and the per-segment timing alone.
    /// </summary>
    [Fact]
    public async Task EditingTurnParagraph_WritesBackToTheSegmentThatHeldTheWords()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        var turn = Assert.Single(fixture.ViewModel.Turns);
        Assert.Equal("Hello there General Kenobi", turn.Text);

        turn.Text = "Hello there General Skywalker";

        Assert.Equal("Hello there", fixture.ViewModel.Segments[0].Text);
        Assert.Equal("General Skywalker", fixture.ViewModel.Segments[1].Text);
        Assert.False(fixture.ViewModel.Segments[0].HasEdit);
        Assert.True(fixture.ViewModel.Segments[1].HasEdit);
        Assert.Equal("General Kenobi", fixture.ViewModel.Segments[1].Segment.OriginalText);
        Assert.Equal(TimeSpan.FromSeconds(2), fixture.ViewModel.Segments[1].Segment.Start);
        Assert.Equal("Hello there General Skywalker", Assert.Single(fixture.ViewModel.Turns).Text);
    }

    [Fact]
    public async Task EditingTurnParagraph_SavePersistsTheEditAndTheEditedFlag()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();

        fixture.ViewModel.Turns[0].Text = "Hello there General Skywalker";
        await fixture.ViewModel.SaveTranscriptCommand.ExecuteAsync(null);

        var reloaded = await fixture.TranscriptRepository.TryLoadAsync(fixture.Recording.DirectoryPath);
        Assert.NotNull(reloaded);
        Assert.True(reloaded.Edited);
        Assert.Equal("Hello there", reloaded.Segments[0].Text);
        Assert.Equal("General Skywalker", reloaded.Segments[1].Text);
        Assert.Equal("General Kenobi", reloaded.Segments[1].OriginalText);
    }

    [Fact]
    public async Task EditingTurnParagraph_WithNoActualChange_LeavesTheTranscriptAlone()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();

        fixture.ViewModel.Turns[0].Text = "Hello there General Kenobi";

        Assert.All(fixture.ViewModel.Segments, segment => Assert.False(segment.HasEdit));
    }

    [Fact]
    public async Task ReplaceAll_ReplacesEveryMatchAcrossSegmentsAndKeepsOriginalText()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        fixture.ViewModel.SearchText = "e";
        fixture.ViewModel.ReplaceText = "3";
        Assert.True(fixture.ViewModel.CanReplace);

        fixture.ViewModel.ReplaceAllMatchesCommand.Execute(null);

        Assert.Equal("H3llo th3r3", fixture.ViewModel.Segments[0].Text);
        Assert.Equal("G3n3ral K3nobi", fixture.ViewModel.Segments[1].Text);
        Assert.Equal("Hello there", fixture.ViewModel.Segments[0].Segment.OriginalText);
        Assert.Contains("Replaced 6 matches", fixture.ViewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(fixture.ViewModel.HasSearchResults);
    }

    [Fact]
    public async Task ReplaceAll_IsCaseInsensitiveAndRedactsWhenTheReplacementIsEmpty()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        fixture.ViewModel.SearchText = "kenobi";
        fixture.ViewModel.ReplaceText = string.Empty;

        fixture.ViewModel.ReplaceAllMatchesCommand.Execute(null);

        Assert.Equal("General", fixture.ViewModel.Segments[1].Text.Trim());
        Assert.Contains("Replaced 1 match.", fixture.ViewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReplaceCurrentMatch_ReplacesOnlyTheCurrentMatch()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        fixture.ViewModel.SearchText = "there";
        fixture.ViewModel.ReplaceText = "here";

        fixture.ViewModel.ReplaceCurrentMatchCommand.Execute(null);

        Assert.Equal("Hello here", fixture.ViewModel.Segments[0].Text);
        Assert.Equal("General Kenobi", fixture.ViewModel.Segments[1].Text);
        Assert.Contains("Replaced 1 match.", fixture.ViewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Replace_WithoutAMatch_IsNotOffered()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();

        Assert.False(fixture.ViewModel.CanReplace);

        fixture.ViewModel.SearchText = "Skywalker";
        Assert.False(fixture.ViewModel.CanReplace);

        fixture.ViewModel.SearchText = "Kenobi";
        Assert.True(fixture.ViewModel.CanReplace);
    }

    [Fact]
    public async Task Segment_WhitespaceOnlyChange_StillFlaggedAsEdited()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        var segment = fixture.ViewModel.Segments[0];
        var original = segment.Text;

        segment.Text = original + " ";

        Assert.True(segment.HasEdit);
    }

    [Fact]
    public async Task CopyTranscript_CopiesTimestampedText_AndCopyPlainText_CopiesPlainText()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();

        fixture.ViewModel.CopyTranscriptCommand.Execute(null);
        Assert.NotNull(fixture.Clipboard.LastText);
        Assert.Contains('[', fixture.Clipboard.LastText);

        fixture.ViewModel.CopyPlainTextCommand.Execute(null);
        Assert.NotNull(fixture.Clipboard.LastText);
        Assert.DoesNotContain('[', fixture.Clipboard.LastText);
    }

    [Fact]
    public async Task ExportTranscript_WritesFileAtDialogChosenDestination()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        var destination = Path.Combine(fixture.Temporary.Path, "export.txt");
        fixture.DialogService.TranscriptExportPath = destination;

        await fixture.ViewModel.ExportTranscriptCommand.ExecuteAsync(null);

        Assert.True(File.Exists(destination));
        var content = await File.ReadAllTextAsync(destination);
        Assert.Contains("Hello there", content);
    }

    [Fact]
    public async Task ExportTranscript_WriteFailure_SurfacesErrorInsteadOfThrowing()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        fixture.DialogService.TranscriptExportPath =
            Path.Combine(fixture.Temporary.Path, "missing-directory", "export.txt");

        await fixture.ViewModel.ExportTranscriptCommand.ExecuteAsync(null);

        Assert.NotNull(fixture.ViewModel.ErrorMessage);
        Assert.False(File.Exists(fixture.DialogService.TranscriptExportPath));
    }

    [Fact]
    public async Task CopyTranscript_ClipboardUnavailable_SurfacesErrorInsteadOfThrowing()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var recording = await Fixture.CreateRecordingAsync(storage, "Clipboard Down");
        var viewModel = new TranscriptionViewModel(
            new StubModelManager(),
            new StubTranscriptionEngine(),
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new ThrowingClipboardService(),
            new WhisperAccelerationManager(new AppDataPaths(temporary.Path)),
            new StubSpeakerModelManager(),
            new StubSpeechModelManager(),
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);
        await viewModel.LoadRecordingAsync(recording, TranscriptionModel.SmallEn, "auto");
        await viewModel.TranscribeCommand.ExecuteAsync(null);

        viewModel.CopyTranscriptCommand.Execute(null);

        Assert.NotNull(viewModel.ErrorMessage);
        viewModel.Dispose();
    }

    [Fact]
    public async Task RenamingSpeaker_UpdatesSegmentAndTurnLabels_AndMarksTranscriptEdited()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        var speaker = Assert.Single(fixture.ViewModel.Speakers);
        Assert.Equal("you", speaker.Id);

        speaker.Name = "Alice";

        Assert.All(fixture.ViewModel.Segments, segment => Assert.Equal("Alice", segment.SpeakerName));
        Assert.All(fixture.ViewModel.Turns, turn => Assert.Equal("Alice", turn.SpeakerName));

        await fixture.ViewModel.SaveTranscriptCommand.ExecuteAsync(null);

        var reloaded = await fixture.TranscriptRepository.TryLoadAsync(fixture.Recording.DirectoryPath);
        Assert.NotNull(reloaded);
        Assert.True(reloaded.Edited);
        Assert.Contains(reloaded.Speakers, candidate => candidate.Name == "Alice");
    }

    [Fact]
    public async Task RenamingSpeaker_RefreshesLabelsInPlace_WithoutRebuildingTurns()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        var speaker = Assert.Single(fixture.ViewModel.Speakers);
        Assert.Equal("you", speaker.Id);

        var capturedTurn = fixture.ViewModel.Turns[0];
        var collectionChangedCount = 0;
        NotifyCollectionChangedEventHandler handler = (_, _) => collectionChangedCount++;
        fixture.ViewModel.Turns.CollectionChanged += handler;

        try
        {
            speaker.Name = "Alice";
            speaker.Name = "Alicia";
        }
        finally
        {
            fixture.ViewModel.Turns.CollectionChanged -= handler;
        }

        Assert.Equal(0, collectionChangedCount);
        Assert.Same(capturedTurn, fixture.ViewModel.Turns[0]);
        Assert.All(fixture.ViewModel.Segments, segment => Assert.Equal("Alicia", segment.SpeakerName));
        Assert.All(fixture.ViewModel.Turns, turn => Assert.Equal("Alicia", turn.SpeakerName));
        Assert.Contains(fixture.ViewModel.Transcript!.Speakers, candidate => candidate.Name == "Alicia");
    }

    [Fact]
    public async Task FontSize_ClampsAndSteps()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();

        fixture.ViewModel.TranscriptFontSize = 12;
        fixture.ViewModel.DecreaseFontSizeCommand.Execute(null);
        Assert.Equal(12, fixture.ViewModel.TranscriptFontSize);
        Assert.Equal("12", fixture.ViewModel.FontSizeLabel);

        fixture.ViewModel.TranscriptFontSize = 24;
        fixture.ViewModel.IncreaseFontSizeCommand.Execute(null);
        Assert.Equal(24, fixture.ViewModel.TranscriptFontSize);
        Assert.Equal("24", fixture.ViewModel.FontSizeLabel);
    }

    [Fact]
    public async Task SelectedTurn_FollowsCurrentSearchMatch()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        fixture.ViewModel.AddSpeakerCommand.Execute(null);
        var newSpeaker = fixture.ViewModel.Speakers.Last();
        fixture.ViewModel.Segments[1].SpeakerId = newSpeaker.Id; // "General Kenobi" segment
        Assert.Equal(2, fixture.ViewModel.Turns.Count);

        fixture.ViewModel.SearchText = "Kenobi";

        Assert.NotNull(fixture.ViewModel.SelectedTurn);
        Assert.Equal(newSpeaker.Id, fixture.ViewModel.SelectedTurn!.SpeakerId);

        fixture.ViewModel.SearchText = string.Empty;

        Assert.Null(fixture.ViewModel.SelectedTurn);
    }

    [Fact]
    public async Task SpeakerColorIndex_IsStablePerSpeaker_AndFollowsReassignment()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        var speaker0 = Assert.Single(fixture.ViewModel.Speakers);
        Assert.Equal(0, speaker0.ColorIndex);
        Assert.All(fixture.ViewModel.Segments, segment => Assert.Equal(0, segment.SpeakerColorIndex));

        fixture.ViewModel.AddSpeakerCommand.Execute(null);
        var speaker1 = fixture.ViewModel.Speakers.Last();
        Assert.Equal(1, speaker1.ColorIndex);

        fixture.ViewModel.Segments[1].SpeakerId = speaker1.Id;

        Assert.Equal(1, fixture.ViewModel.Segments[1].SpeakerColorIndex);
        Assert.Equal(0, fixture.ViewModel.Segments[0].SpeakerColorIndex);

        fixture.ViewModel.AddSpeakerCommand.Execute(null);
        var speaker2 = fixture.ViewModel.Speakers.Last();
        Assert.Equal(2, speaker2.ColorIndex);
    }

    [Fact]
    public async Task TranscriptionCompleted_RaisedOnlyForRealTranscription()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var recording = await Fixture.CreateRecordingAsync(storage, "Completed event test");
        var viewModel = new TranscriptionViewModel(
            new StubModelManager(),
            new StubTranscriptionEngine(),
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(new AppDataPaths(temporary.Path)),
            new StubSpeakerModelManager(),
            new StubSpeechModelManager(),
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);
        var raisedCount = 0;
        viewModel.TranscriptionCompleted += (_, _) => raisedCount++;

        await viewModel.LoadRecordingAsync(recording, TranscriptionModel.SmallEn, "auto");
        await viewModel.TranscribeCommand.ExecuteAsync(null);

        Assert.Equal(1, raisedCount);

        await viewModel.LoadRecordingAsync(recording, TranscriptionModel.SmallEn, "auto");

        Assert.Equal(1, raisedCount);

        viewModel.Dispose();
    }

    [Fact]
    public async Task ReassigningSegmentSpeaker_RebuildsTurnsAndMarksEdited()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        Assert.Single(fixture.ViewModel.Turns); // both stub segments start on the single "you" speaker.

        fixture.ViewModel.AddSpeakerCommand.Execute(null);
        var newSpeaker = fixture.ViewModel.Speakers.Last();
        Assert.Equal("manual-1", newSpeaker.Id);

        fixture.ViewModel.Segments[1].SpeakerId = newSpeaker.Id;

        Assert.Equal(2, fixture.ViewModel.Turns.Count);

        await fixture.ViewModel.SaveTranscriptCommand.ExecuteAsync(null);
        var reloaded = await fixture.TranscriptRepository.TryLoadAsync(fixture.Recording.DirectoryPath);
        Assert.NotNull(reloaded);
        Assert.True(reloaded.Edited);
    }

    [Fact]
    public async Task TranscribeAsync_IdentifySpeakersOnButModelsMissing_TranscribesAnywayAndReportsSkip()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var recording = await Fixture.CreateRecordingAsync(storage, "No speaker models");
        var speakerModels = new StubSpeakerModelManager { IsInstalled = false };
        var speechModel = new StubSpeechModelManager { IsInstalled = true };
        var engine = new CapturingTranscriptionEngine();
        var viewModel = new TranscriptionViewModel(
            new StubModelManager(),
            engine,
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(new AppDataPaths(temporary.Path)),
            speakerModels,
            speechModel,
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);
        await viewModel.LoadRecordingAsync(recording, TranscriptionModel.SmallEn, "auto");
        viewModel.IdentifySpeakers = true;

        await viewModel.TranscribeCommand.ExecuteAsync(null);

        Assert.NotNull(engine.Request);
        Assert.False(engine.Request.IdentifySpeakers);
        Assert.Contains("speaker identification skipped", viewModel.StatusMessage, StringComparison.Ordinal);
        viewModel.Dispose();
    }

    [Fact]
    public async Task TranscribeAsync_OneSpeakerRequestedAndModelsMissing_StillIdentifiesSpeakers()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var recording = await Fixture.CreateRecordingAsync(storage, "One speaker");
        var speakerModels = new StubSpeakerModelManager { IsInstalled = false };
        var engine = new CapturingTranscriptionEngine();
        var viewModel = new TranscriptionViewModel(
            new StubModelManager(),
            engine,
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(new AppDataPaths(temporary.Path)),
            speakerModels,
            new StubSpeechModelManager { IsInstalled = true },
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);
        await viewModel.LoadRecordingAsync(recording, TranscriptionModel.SmallEn, "auto");
        viewModel.IdentifySpeakers = true;
        viewModel.ExpectedSpeakerCount = 1;

        await viewModel.TranscribeCommand.ExecuteAsync(null);

        Assert.NotNull(engine.Request);
        Assert.True(engine.Request.IdentifySpeakers);
        Assert.Equal(1, engine.Request.ExpectedSpeakerCount);
        Assert.DoesNotContain("speaker identification skipped", viewModel.StatusMessage, StringComparison.Ordinal);
        viewModel.Dispose();
    }

    [Fact]
    public async Task AddSpeaker_YieldsManualIdAndNonCollidingSpeakerName()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();

        fixture.ViewModel.AddSpeakerCommand.Execute(null);

        var added = fixture.ViewModel.Speakers.Last();
        Assert.Equal("manual-1", added.Id);
        Assert.DoesNotContain(fixture.ViewModel.Speakers.Take(fixture.ViewModel.Speakers.Count - 1), existing => existing.Name == added.Name);
    }

    [Fact]
    public async Task SeekSegment_SeeksPlaybackServiceToSegmentStart()
    {
        await using var fixture = await Fixture.CreateWithTranscriptAsync();
        var segment = fixture.ViewModel.Segments[1];

        fixture.ViewModel.SeekSegmentCommand.Execute(segment);

        Assert.Equal(segment.Segment.Start, fixture.Playback.LastSeek);
        Assert.Equal(segment, fixture.ViewModel.SelectedTranscriptSegment);
    }

    [Fact]
    public async Task TranscribeAsync_RecordingSwitchedMidTranscription_SavesUnderOriginalRecordingOnly()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var recordingA = await Fixture.CreateRecordingAsync(storage, "Recording A");
        var recordingB = await Fixture.CreateRecordingAsync(storage, "Recording B");

        var transcriptRepository = new SaveDestinationSpyTranscriptRepository(new TranscriptRepository());
        var engine = new GatedTranscriptionEngine();
        var viewModel = new TranscriptionViewModel(
            new StubModelManager(),
            engine,
            transcriptRepository,
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(new AppDataPaths(temporary.Path)),
            new StubSpeakerModelManager(),
            new StubSpeechModelManager(),
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);

        await viewModel.LoadRecordingAsync(recordingA, TranscriptionModel.SmallEn, "auto");
        var transcribeTask = viewModel.TranscribeCommand.ExecuteAsync(null);

        // Simulate the user switching to a different recording while A's transcription is still in
        // flight (this also requests cancellation of A's operation, which the gated engine and the spy
        // repository both deliberately don't honor in time, reproducing the realistic race window).
        await viewModel.LoadRecordingAsync(recordingB, TranscriptionModel.SmallEn, "auto");

        engine.Release();
        await transcribeTask;

        Assert.Equal(recordingA.DirectoryPath, transcriptRepository.LastSavedDirectory);
        // The UI now shows B; it must not have been overwritten with A's just-completed transcript.
        Assert.Null(viewModel.Transcript);

        viewModel.Dispose();
    }

    [Fact]
    public async Task TranscribeAsync_ImportedVideoUsesNormalizedMixPath()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var storage = new RecordingStorage(paths);
        var session = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = new RecordingMetadata
        {
            Id = session.Id,
            CreatedAt = DateTimeOffset.Now,
            State = RecordingState.Completed,
            DurationMs = 1_000,
            MixFile = "mix.wav",
            Microphone = new MicrophoneMetadata(),
            ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
            ImportedAudio = new ImportedAudioMetadata
            {
                OriginalFileName = "video.mp4",
                ManagedFile = null,
                Extension = ".mp4",
            },
        };
        await File.WriteAllBytesAsync(session.MixFile, [0]);
        await storage.SaveMetadataAsync(session, metadata);
        var recording = new RecordingCatalogItem(session.DirectoryPath, metadata);
        var engine = new CapturingTranscriptionEngine();
        var viewModel = new TranscriptionViewModel(
            new StubModelManager(),
            engine,
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(paths),
            new StubSpeakerModelManager(),
            new StubSpeechModelManager(),
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);

        await viewModel.LoadRecordingAsync(recording, TranscriptionModel.SmallEn, "auto");
        await viewModel.TranscribeCommand.ExecuteAsync(null);

        Assert.NotNull(engine.Request);
        Assert.Equal(recording.MixPath, engine.Request.MicrophonePath);
        Assert.Null(engine.Request.ComputerPath);
        Assert.Equal(TranscriptSource.Imported, engine.Request.SingleTrackSource);
        viewModel.Dispose();
    }

    /// <summary>
    /// Reproduces the owner's 2026-09-12 finding: requesting a fixed speaker count on an imported
    /// recording can come back with every diarized segment attributed to a single speaker id even
    /// though the diarizer's log line claimed the requested count. The status line must say so
    /// honestly instead of silently reporting a plain "Transcription complete".
    /// </summary>
    [Fact]
    public async Task TranscribeAsync_FewerSpeakersFoundThanExpected_AppendsHonestHint()
    {
        var status = await RunTwoSpeakerRequestAsync(("imported-1", 0, 5), ("imported-1", 5, 10));

        Assert.Contains("Only 1 of 2 expected speakers could be told apart.", status, StringComparison.Ordinal);
    }

    /// <summary>
    /// The 24 Nov work-laptop result: a requested second speaker held 19 s of a 30 minute track.
    /// That clears the 15 s clustering cap but is about 1 % of the speech, so it is not a speaker
    /// that was really told apart.
    /// </summary>
    [Fact]
    public async Task TranscribeAsync_NearlyEmptySecondSpeaker_AppendsHonestHint()
    {
        var status = await RunTwoSpeakerRequestAsync(("imported-1", 0, 1817), ("imported-2", 1817, 1836));

        Assert.Contains("Only 1 of 2 expected speakers could be told apart.", status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TranscribeAsync_TwoRealSpeakers_AddsNoHint()
    {
        var status = await RunTwoSpeakerRequestAsync(("imported-1", 0, 1000), ("imported-2", 1000, 1836));

        Assert.DoesNotContain("expected speakers", status, StringComparison.Ordinal);
    }

    private static async Task<string> RunTwoSpeakerRequestAsync(params (string SpeakerId, double Start, double End)[] spans)
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var storage = new RecordingStorage(paths);
        var session = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = new RecordingMetadata
        {
            Id = session.Id,
            CreatedAt = DateTimeOffset.Now,
            State = RecordingState.Completed,
            DurationMs = 60_000,
            MixFile = "mix.wav",
            Microphone = new MicrophoneMetadata(),
            ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
            ImportedAudio = new ImportedAudioMetadata
            {
                OriginalFileName = "meeting.wav",
                ManagedFile = "mix.wav",
                Extension = ".wav",
            },
        };
        await File.WriteAllBytesAsync(session.MixFile, [0]);
        await storage.SaveMetadataAsync(session, metadata);
        var recording = new RecordingCatalogItem(session.DirectoryPath, metadata);

        var scriptedTranscript = new Transcript
        {
            RecordingId = session.Id,
            GeneratedAt = DateTimeOffset.Now,
            Model = TranscriptionModel.SmallEn,
            Language = "auto",
            DurationMs = 60_000,
            Status = TranscriptStatus.Complete,
            Segments = spans
                .Select((span, index) => new TranscriptSegment
                {
                    Id = $"seg-{index + 1}",
                    Source = TranscriptSource.Imported,
                    Start = TimeSpan.FromSeconds(span.Start),
                    End = TimeSpan.FromSeconds(span.End),
                    OriginalText = "Words",
                    Text = "Words",
                    SpeakerId = span.SpeakerId,
                })
                .ToList(),
            Speakers =
            [
                new TranscriptSpeaker { Id = "imported-1", Name = "Speaker 1", Source = TranscriptSource.Imported },
                new TranscriptSpeaker { Id = "imported-2", Name = "Speaker 2", Source = TranscriptSource.Imported },
            ],
        };
        var engine = new ScriptedTranscriptionEngine(scriptedTranscript);
        var viewModel = new TranscriptionViewModel(
            new StubModelManager(),
            engine,
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(paths),
            new StubSpeakerModelManager(),
            new StubSpeechModelManager(),
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);

        await viewModel.LoadRecordingAsync(recording, TranscriptionModel.SmallEn, "auto");
        viewModel.IdentifySpeakers = true;
        viewModel.ExpectedSpeakerCount = 2;

        await viewModel.TranscribeCommand.ExecuteAsync(null);

        var status = viewModel.StatusMessage;
        viewModel.Dispose();
        return status;
    }

    /// <summary>
    /// The honest-hint text must not appear when the diarizer actually delivered the requested speaker
    /// count, nor when the owner left the expected count on Auto (0) — there is no requested number to
    /// fall short of.
    /// </summary>
    [Fact]
    public async Task TranscribeAsync_ExpectedSpeakerCountMetOrAuto_DoesNotAppendHint()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var storage = new RecordingStorage(paths);
        var session = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = new RecordingMetadata
        {
            Id = session.Id,
            CreatedAt = DateTimeOffset.Now,
            State = RecordingState.Completed,
            DurationMs = 60_000,
            MixFile = "mix.wav",
            Microphone = new MicrophoneMetadata(),
            ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
            ImportedAudio = new ImportedAudioMetadata
            {
                OriginalFileName = "meeting.wav",
                ManagedFile = "mix.wav",
                Extension = ".wav",
            },
        };
        await File.WriteAllBytesAsync(session.MixFile, [0]);
        await storage.SaveMetadataAsync(session, metadata);
        var recording = new RecordingCatalogItem(session.DirectoryPath, metadata);

        Transcript BuildTranscript(params string[] speakerIds)
        {
            var segments = speakerIds.Select((speakerId, index) => new TranscriptSegment
            {
                Id = $"seg-{index}",
                Source = TranscriptSource.Imported,
                Start = TimeSpan.FromSeconds(index * 5),
                End = TimeSpan.FromSeconds((index + 1) * 5),
                OriginalText = $"Line {index}",
                Text = $"Line {index}",
                SpeakerId = speakerId,
            }).ToList();
            var speakers = speakerIds.Distinct(StringComparer.Ordinal)
                .Select(speakerId => new TranscriptSpeaker { Id = speakerId, Name = speakerId, Source = TranscriptSource.Imported })
                .ToList();
            return new Transcript
            {
                RecordingId = session.Id,
                GeneratedAt = DateTimeOffset.Now,
                Model = TranscriptionModel.SmallEn,
                Language = "auto",
                DurationMs = 60_000,
                Status = TranscriptStatus.Complete,
                Segments = segments,
                Speakers = speakers,
            };
        }

        var engine = new ScriptedTranscriptionEngine(BuildTranscript("imported-1", "imported-2"));
        var viewModel = new TranscriptionViewModel(
            new StubModelManager(),
            engine,
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(paths),
            new StubSpeakerModelManager(),
            new StubSpeechModelManager(),
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);

        await viewModel.LoadRecordingAsync(recording, TranscriptionModel.SmallEn, "auto");
        viewModel.IdentifySpeakers = true;
        viewModel.ExpectedSpeakerCount = 2;

        await viewModel.TranscribeCommand.ExecuteAsync(null);

        Assert.DoesNotContain("Only", viewModel.StatusMessage, StringComparison.Ordinal);

        // Now Auto mode (0): even a single-speaker result has no requested count to fall short of.
        engine.Result = BuildTranscript("imported-1");
        viewModel.ExpectedSpeakerCount = 0;

        await viewModel.TranscribeCommand.ExecuteAsync(null);

        Assert.DoesNotContain("Only", viewModel.StatusMessage, StringComparison.Ordinal);
        viewModel.Dispose();
    }

    [Fact]
    public async Task DownloadAsync_RecordingSwitchedMidDownload_PreservesNewSelectionAndStatus()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var storage = new RecordingStorage(paths);
        var recordingA = await Fixture.CreateRecordingAsync(storage, "Recording A");
        var recordingB = await Fixture.CreateRecordingAsync(storage, "Recording B");
        var models = new GatedDownloadModelManager();
        var viewModel = new TranscriptionViewModel(
            models,
            new StubTranscriptionEngine(),
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(paths),
            new StubSpeakerModelManager(),
            new StubSpeechModelManager(),
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);

        await viewModel.LoadRecordingAsync(recordingA, TranscriptionModel.TinyEn, "auto");
        var download = viewModel.DownloadModelCommand.ExecuteAsync(null);
        await models.Started;
        await viewModel.LoadRecordingAsync(recordingB, TranscriptionModel.SmallEn, "auto");

        models.Release();
        await download;

        Assert.Equal(TranscriptionModel.SmallEn, viewModel.SelectedModel?.Model);
        Assert.Equal("Recording is ready for optional local transcription.", viewModel.StatusMessage);
        viewModel.Dispose();
    }

    /// <summary>
    /// Reproduces the owner's report that cancel did nothing for minutes while speaker identification
    /// ran: <see cref="DiarizationPhaseTranscriptionEngine"/> runs the real
    /// <see cref="WhisperDesk.Transcription.Speakers.CancellableSpeakerDiarization"/> wrapper against a
    /// <see cref="StubSpeakerDiarizer"/> that ignores cancellation for a while (modelling one in-flight,
    /// uninterruptible native chunk). Cancel must return control long before that delay elapses, and the
    /// status message must name the diarization phase, per the checkpoint 8b cancellation contract.
    /// </summary>
    [Fact]
    public async Task TranscribeAsync_CancelDuringSpeakerIdentification_ReturnsPromptlyWithDiarizationWording()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var storage = new RecordingStorage(paths);
        var recording = await Fixture.CreateRecordingAsync(storage, "Cancel during diarization");

        var diarizer = new StubSpeakerDiarizer { SimulateUncancellableDelay = TimeSpan.FromSeconds(5) };
        var engine = new DiarizationPhaseTranscriptionEngine(diarizer);
        var viewModel = new TranscriptionViewModel(
            new StubModelManager(),
            engine,
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(paths),
            new StubSpeakerModelManager(),
            new StubSpeechModelManager(),
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);

        await viewModel.LoadRecordingAsync(recording, TranscriptionModel.SmallEn, "auto");

        var transcribeTask = viewModel.TranscribeCommand.ExecuteAsync(null);
        // Let the command reach and report the diarization-phase progress message before cancelling.
        await Task.Delay(TimeSpan.FromMilliseconds(50));

        var stopwatch = Stopwatch.StartNew();
        viewModel.CancelCommand.Execute(null);
        await transcribeTask;
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"Cancel took {stopwatch.Elapsed}, expected well under the stub's 5s uncancellable delay.");
        Assert.Equal(1, diarizer.CallCount);
        Assert.Equal(
            "Transcription canceled. Speaker identification is finishing its current chunk in the background; its result is discarded.",
            viewModel.StatusMessage);

        viewModel.Dispose();
    }

    [Fact]
    public async Task DownloadSpeechModel_WhileInFlight_DisablesDownloadAndRemove_ThenInstalls()
    {
        using var temporary = new TemporaryDirectory();
        var speechModel = new GatedDownloadSpeechModelManager();
        var viewModel = new TranscriptionViewModel(
            new StubModelManager(),
            new StubTranscriptionEngine(),
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(new AppDataPaths(temporary.Path)),
            new StubSpeakerModelManager(),
            speechModel,
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);

        Assert.True(viewModel.CanDownloadSpeechModel);
        Assert.False(viewModel.CanRemoveSpeechModel);
        Assert.Contains("not installed", viewModel.SpeechModelStateLabel, StringComparison.Ordinal);

        var download = viewModel.DownloadSpeechModelCommand.ExecuteAsync(null);
        await speechModel.Started;

        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.CanDownloadSpeechModel);
        Assert.False(viewModel.CanRemoveSpeechModel);

        speechModel.Release();
        await download;

        Assert.True(viewModel.IsSpeechModelInstalled);
        Assert.False(viewModel.CanDownloadSpeechModel);
        Assert.True(viewModel.CanRemoveSpeechModel);
        Assert.Equal("Silence detection model installed.", viewModel.StatusMessage);
        Assert.Equal("Silence detection model installed", viewModel.SpeechModelStateLabel);
        viewModel.Dispose();
    }

    [Fact]
    public async Task RemoveSpeechModelCommand_CallsDeleteAsync_AndUpdatesState()
    {
        using var temporary = new TemporaryDirectory();
        var speechModel = new StubSpeechModelManager { IsInstalled = true };
        var viewModel = new TranscriptionViewModel(
            new StubModelManager(),
            new StubTranscriptionEngine(),
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(new AppDataPaths(temporary.Path)),
            new StubSpeakerModelManager(),
            speechModel,
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);

        Assert.True(viewModel.CanRemoveSpeechModel);
        Assert.False(viewModel.CanDownloadSpeechModel);

        await viewModel.RemoveSpeechModelCommand.ExecuteAsync(null);

        Assert.Equal(1, speechModel.DeleteCalls);
        Assert.False(viewModel.IsSpeechModelInstalled);
        Assert.True(viewModel.CanDownloadSpeechModel);
        Assert.False(viewModel.CanRemoveSpeechModel);
        Assert.Equal("Silence detection model removed.", viewModel.StatusMessage);
        viewModel.Dispose();
    }

    [Fact]
    public async Task TranscribeAsync_SpeechModelMissing_AppendsSilenceSkippingSuffix()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var recording = await Fixture.CreateRecordingAsync(storage, "No speech model");
        var speechModel = new StubSpeechModelManager { IsInstalled = false };
        var viewModel = new TranscriptionViewModel(
            new StubModelManager(),
            new StubTranscriptionEngine(),
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(new AppDataPaths(temporary.Path)),
            new StubSpeakerModelManager(),
            speechModel,
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);
        await viewModel.LoadRecordingAsync(recording, TranscriptionModel.SmallEn, "auto");

        await viewModel.TranscribeCommand.ExecuteAsync(null);

        Assert.EndsWith(
            " · silence skipping unavailable: silence detection model is not installed.",
            viewModel.StatusMessage,
            StringComparison.Ordinal);
        viewModel.Dispose();
    }

    [Fact]
    public async Task TranscribeAsync_SpeechModelInstalled_DoesNotAppendSilenceSkippingSuffix()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var recording = await Fixture.CreateRecordingAsync(storage, "Has speech model");
        var speechModel = new StubSpeechModelManager { IsInstalled = true };
        var viewModel = new TranscriptionViewModel(
            new StubModelManager(),
            new StubTranscriptionEngine(),
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(new AppDataPaths(temporary.Path)),
            new StubSpeakerModelManager(),
            speechModel,
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);
        await viewModel.LoadRecordingAsync(recording, TranscriptionModel.SmallEn, "auto");

        await viewModel.TranscribeCommand.ExecuteAsync(null);

        Assert.DoesNotContain("silence skipping unavailable", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal("Transcription complete", viewModel.StatusMessage);
        viewModel.Dispose();
    }

    internal sealed class Fixture : IAsyncDisposable
    {
        private Fixture(
            TemporaryDirectory temporary,
            RecordingCatalogItem recording,
            TranscriptionViewModel viewModel,
            TranscriptRepository transcriptRepository,
            FakeClipboardService clipboard,
            FakeDesktopDialogService dialogService,
            FakePlaybackService playback)
        {
            Temporary = temporary;
            Recording = recording;
            ViewModel = viewModel;
            TranscriptRepository = transcriptRepository;
            Clipboard = clipboard;
            DialogService = dialogService;
            Playback = playback;
        }

        public TemporaryDirectory Temporary { get; }

        public RecordingCatalogItem Recording { get; }

        public TranscriptionViewModel ViewModel { get; }

        public TranscriptRepository TranscriptRepository { get; }

        public FakeClipboardService Clipboard { get; }

        public FakeDesktopDialogService DialogService { get; }

        public FakePlaybackService Playback { get; }

        public static async Task<RecordingCatalogItem> CreateRecordingAsync(RecordingStorage storage, string name)
        {
            var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
            var metadata = new RecordingMetadata
            {
                Id = paths.Id,
                CreatedAt = DateTimeOffset.Now,
                Name = name,
                State = RecordingState.Completed,
                DurationMs = 4_000,
                MixFile = "mix.wav",
                Microphone = new MicrophoneMetadata { Enabled = true, File = "mic.wav" },
                ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
            };
            await File.WriteAllBytesAsync(paths.MixFile, [0]);
            await storage.SaveMetadataAsync(paths, metadata);
            return new RecordingCatalogItem(paths.DirectoryPath, metadata);
        }

        public static async Task<Fixture> CreateWithTranscriptAsync()
        {
            var temporary = new TemporaryDirectory();
            var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
            var recording = await CreateRecordingAsync(storage, "Test recording");

            var transcriptRepository = new TranscriptRepository();
            var transcriptExporter = new TranscriptExporter();
            var playback = new FakePlaybackService();
            var dialogService = new FakeDesktopDialogService();
            var clipboard = new FakeClipboardService();
            var viewModel = new TranscriptionViewModel(
                new StubModelManager(),
                new StubTranscriptionEngine(),
                transcriptRepository,
                transcriptExporter,
                playback,
                dialogService,
                clipboard,
                new WhisperAccelerationManager(new AppDataPaths(temporary.Path)),
                new StubSpeakerModelManager(),
                new StubSpeechModelManager(),
                new StubSpeakerReidentifier(),
                NullLogger<TranscriptionViewModel>.Instance);

            await viewModel.LoadRecordingAsync(recording, TranscriptionModel.SmallEn, "auto");
            await viewModel.TranscribeCommand.ExecuteAsync(null);

            return new Fixture(temporary, recording, viewModel, transcriptRepository, clipboard, dialogService, playback);
        }

        public ValueTask DisposeAsync()
        {
            ViewModel.Dispose();
            Temporary.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class CapturingTranscriptionEngine : ITranscriptionEngine
    {
        public TranscriptionRequest? Request { get; private set; }

        public Task<Transcript> TranscribeAsync(
            TranscriptionRequest request,
            IProgress<TranscriptionProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult(new Transcript
            {
                RecordingId = request.RecordingId,
                GeneratedAt = DateTimeOffset.Now,
                Model = request.Model,
                Language = request.Language,
                DurationMs = (long)request.Duration.TotalMilliseconds,
                Status = TranscriptStatus.Complete,
            });
        }
    }
}
