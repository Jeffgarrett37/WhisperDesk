using WhisperDesk.App.ViewModels;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Tests;

/// <summary>
/// Stage D of the mock-fidelity redesign: view original, speaker split, the find counter, and the
/// click-to-edit row state. Every one of them must leave <c>OriginalText</c>, timings and (for text edits)
/// speaker ids alone.
/// </summary>
public sealed class TranscriptStageDTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>
    /// You (mic) says "alpha one"; Computer-1 says "beta extrusion" then "gamma" (one turn of two
    /// segments); You says "delta extrusion" and "epsilon extrusion" (one turn).
    /// </summary>
    private static Transcript Build(string recordingId)
    {
        TranscriptSegment Segment(string id, TranscriptSource source, double start, string text, string? speakerId = null) => new()
        {
            Id = id,
            Source = source,
            Start = S(start),
            End = S(start + 1),
            OriginalText = text,
            Text = text,
            SpeakerId = speakerId,
        };

        var transcript = new Transcript
        {
            RecordingId = recordingId,
            GeneratedAt = DateTimeOffset.Now,
            Language = "auto",
            Status = TranscriptStatus.Complete,
            Segments =
            [
                Segment("a", TranscriptSource.You, 1, "alpha one"),
                Segment("b", TranscriptSource.Computer, 3, "beta extrusion"),
                Segment("c", TranscriptSource.Computer, 5, "gamma"),
                Segment("d", TranscriptSource.You, 8, "delta extrusion"),
                Segment("e", TranscriptSource.You, 10, "epsilon extrusion"),
            ],
        };
        TranscriptSpeakers.EnsureConsistent(transcript);
        return transcript;
    }

    private static async Task<TranscriptionViewModelTests.Fixture> CreateAsync()
    {
        var fixture = await TranscriptionViewModelTests.Fixture.CreateWithTranscriptAsync();
        fixture.ViewModel.Transcript = Build(fixture.Recording.Metadata.Id);
        return fixture;
    }

    // ---- View original --------------------------------------------------------------------------------

    [Fact]
    public async Task ViewOriginal_IsHiddenAndInertWhileThereAreNoEdits()
    {
        await using var fixture = await CreateAsync();
        var view = fixture.ViewModel;

        Assert.False(view.HasEdits);
        Assert.False(view.ShowViewOriginalChip);

        view.ToggleShowOriginalCommand.Execute(null);

        Assert.False(view.IsShowingOriginal);
    }

    [Fact]
    public async Task ViewOriginal_AppearsOnceATextIsEditedAndRendersTheOriginalReadOnly()
    {
        await using var fixture = await CreateAsync();
        var view = fixture.ViewModel;
        view.Turns[1].Text = "beta CHANGED gamma";

        Assert.True(view.HasEdits);
        Assert.True(view.ShowViewOriginalChip);
        Assert.Equal("Edited · view original", view.ViewOriginalChipText);
        var turn = view.Turns[1];
        Assert.Equal("beta CHANGED gamma", turn.DisplayText);

        view.ToggleShowOriginalCommand.Execute(null);

        Assert.True(view.IsShowingOriginal);
        Assert.Equal("Showing original · back to edited", view.ViewOriginalChipText);
        Assert.Equal("beta extrusion gamma", turn.DisplayText);
        Assert.Equal("beta extrusion", view.Segments[1].DisplayText);
        Assert.False(turn.BeginEditCommand.CanExecute(null));
        Assert.False(view.Segments[1].BeginEditCommand.CanExecute(null));
        Assert.False(view.CanEditTranscript);

        view.ToggleShowOriginalCommand.Execute(null);

        Assert.False(view.IsShowingOriginal);
        Assert.Equal("beta CHANGED gamma", turn.DisplayText);
        Assert.True(turn.BeginEditCommand.CanExecute(null));
        Assert.True(view.CanEditTranscript);
    }

    [Fact]
    public async Task ViewOriginal_DisablesReplaceAndSaveAndNeverChangesTheText()
    {
        await using var fixture = await CreateAsync();
        var view = fixture.ViewModel;
        view.Segments[0].Text = "alpha edited";
        view.SearchText = "extrusion";
        view.ReplaceText = "X";
        Assert.True(view.CanReplace);
        view.ToggleShowOriginalCommand.Execute(null);

        Assert.False(view.CanReplace);
        view.ReplaceAllMatchesCommand.Execute(null);
        view.ReplaceCurrentMatchCommand.Execute(null);
        await view.SaveTranscriptCommand.ExecuteAsync(null);

        Assert.Equal("beta extrusion", view.Segments[1].Segment.Text);
        Assert.Equal("alpha edited", view.Segments[0].Segment.Text);
        var onDisk = await fixture.TranscriptRepository.TryLoadAsync(fixture.Recording.DirectoryPath);
        Assert.DoesNotContain(onDisk!.Segments, segment => segment.Text == "alpha edited");

        view.ToggleShowOriginalCommand.Execute(null);
        Assert.True(view.CanReplace);
        await view.SaveTranscriptCommand.ExecuteAsync(null);
        onDisk = await fixture.TranscriptRepository.TryLoadAsync(fixture.Recording.DirectoryPath);
        Assert.Contains(onDisk!.Segments, segment => segment.Text == "alpha edited");
        Assert.Equal("alpha one", onDisk.Segments.Single(segment => segment.Id == "a").OriginalText);
    }

    [Fact]
    public async Task ViewOriginal_EndsAnEditInProgressAndResetsForANewTranscript()
    {
        await using var fixture = await CreateAsync();
        var view = fixture.ViewModel;
        view.Segments[0].Text = "alpha edited";
        view.Turns[0].BeginEditCommand.Execute(null);
        Assert.True(view.Turns[0].IsEditing);

        view.ToggleShowOriginalCommand.Execute(null);
        Assert.False(view.Turns[0].IsEditing);

        view.Transcript = Build(fixture.Recording.Metadata.Id);
        Assert.False(view.IsShowingOriginal);
        Assert.False(view.ShowViewOriginalChip);
    }

    [Fact]
    public async Task ViewOriginal_RebuiltTurnsStayOnTheOriginal()
    {
        await using var fixture = await CreateAsync();
        var view = fixture.ViewModel;
        view.Segments[2].Text = "gamma edited";
        view.ToggleShowOriginalCommand.Execute(null);

        // A speaker reassignment rebuilds the turn view models; they must come back showing the original.
        view.Segments[2].SpeakerId = "you";

        Assert.True(view.IsShowingOriginal);
        Assert.All(view.Turns, turn => Assert.True(turn.IsShowingOriginal));
        Assert.DoesNotContain(view.Turns, turn => turn.DisplayText.Contains("edited", StringComparison.Ordinal));
    }

    // ---- Split speaker --------------------------------------------------------------------------------

    [Fact]
    public async Task SplitSpeaker_MovesTheSelectedTurnToANewSpeakerOnTheSameSource()
    {
        await using var fixture = await CreateAsync();
        var view = fixture.ViewModel;
        var computer = view.Speakers.Single(speaker => speaker.Id == "computer-1");
        view.SelectedTranscriptSegment = view.Segments[1];
        Assert.Equal("computer-1", view.SelectedTurn!.SpeakerId);

        view.SplitSpeakerCommand.Execute(computer);

        var created = view.Speakers.Single(speaker => speaker.Id == "manual-1");
        Assert.Equal(TranscriptSource.Computer, created.Speaker.Source);
        Assert.Equal(created.Id, view.Segments[1].SpeakerId);
        Assert.Equal(created.Id, view.Segments[2].SpeakerId);
        Assert.Equal("a", view.Segments[0].Id);
        Assert.Equal("you", view.Segments[0].SpeakerId);

        // Text, OriginalText and timings are untouched.
        for (var index = 0; index < view.Segments.Count; index++)
        {
            var segment = view.Segments[index].Segment;
            var expected = Build("r").Segments[index];
            Assert.Equal(expected.Text, segment.Text);
            Assert.Equal(expected.OriginalText, segment.OriginalText);
            Assert.Equal(expected.Start, segment.Start);
            Assert.Equal(expected.End, segment.End);
        }

        Assert.Equal(created.Name, view.Turns.Single(turn => turn.SpeakerId == created.Id).SpeakerName);
        Assert.Contains("Save edits", view.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SplitSpeaker_PersistsThroughSaveEdits()
    {
        await using var fixture = await CreateAsync();
        var view = fixture.ViewModel;
        view.SelectedTranscriptSegment = view.Segments[1];

        view.SplitSpeakerCommand.Execute(view.Speakers.Single(speaker => speaker.Id == "computer-1"));
        await view.SaveTranscriptCommand.ExecuteAsync(null);

        var onDisk = await fixture.TranscriptRepository.TryLoadAsync(fixture.Recording.DirectoryPath);
        Assert.NotNull(onDisk);
        Assert.True(onDisk.Edited);
        Assert.Contains(onDisk.Speakers, speaker => speaker.Id == "manual-1" && speaker.Source == TranscriptSource.Computer);
        Assert.Equal("manual-1", onDisk.Segments.Single(segment => segment.Id == "b").SpeakerId);
        Assert.Equal("beta extrusion", onDisk.Segments.Single(segment => segment.Id == "b").OriginalText);
    }

    [Fact]
    public async Task SplitSpeaker_WithTheSelectionOnAnotherSpeakerOnlyAddsTheSpeaker()
    {
        await using var fixture = await CreateAsync();
        var view = fixture.ViewModel;
        var computer = view.Speakers.Single(speaker => speaker.Id == "computer-1");
        view.SelectedTranscriptSegment = view.Segments[0];
        var before = view.Segments.Select(segment => segment.SpeakerId).ToArray();

        view.SplitSpeakerCommand.Execute(computer);

        Assert.Equal(before, view.Segments.Select(segment => segment.SpeakerId).ToArray());
        Assert.Equal(TranscriptSource.Computer, view.Speakers.Single(speaker => speaker.Id == "manual-1").Speaker.Source);
    }

    [Fact]
    public async Task SplitSpeaker_IsRefusedForTheMicrophoneSpeaker()
    {
        await using var fixture = await CreateAsync();
        var view = fixture.ViewModel;
        var you = view.Speakers.Single(speaker => speaker.Id == "you");
        var count = view.Speakers.Count;

        Assert.True(you.IsMicrophone);
        Assert.False(you.CanSplit);
        view.SplitSpeakerCommand.Execute(you);

        Assert.Equal(count, view.Speakers.Count);
        Assert.True(view.Speakers.Single(speaker => speaker.Id == "computer-1").CanSplit);
    }

    [Fact]
    public async Task IdentifySpeakersAgain_IsDisabledWithoutComputerAudio()
    {
        await using var fixture = await CreateAsync();

        // The fixture's recording has a microphone only, so there is nothing to identify.
        Assert.False(fixture.ViewModel.ReidentifySpeakersCommand.CanExecute(null));
        Assert.Contains("no computer or imported audio", fixture.ViewModel.ReidentifyTooltip);
    }

    // ---- Find counter and current match ---------------------------------------------------------------

    [Fact]
    public async Task SearchCounter_ReadsNOfMAndFollowsNextAndPrevious()
    {
        await using var fixture = await CreateAsync();
        var view = fixture.ViewModel;
        Assert.Equal(string.Empty, view.SearchCounter);

        view.SearchText = "extrusion";
        Assert.Equal("1 of 3", view.SearchCounter);
        view.NextSearchResultCommand.Execute(null);
        Assert.Equal("2 of 3", view.SearchCounter);
        view.NextSearchResultCommand.Execute(null);
        view.NextSearchResultCommand.Execute(null);
        Assert.Equal("1 of 3", view.SearchCounter);
        view.PreviousSearchResultCommand.Execute(null);
        Assert.Equal("3 of 3", view.SearchCounter);

        view.SearchText = "nothing-like-this";
        Assert.Equal("No matches", view.SearchCounter);
        view.SearchText = string.Empty;
        Assert.Equal(string.Empty, view.SearchCounter);
    }

    [Fact]
    public async Task CurrentMatch_StrengthensOnlyTheMatchInTheParagraphThatHoldsIt()
    {
        await using var fixture = await CreateAsync();
        var view = fixture.ViewModel;
        view.SearchText = "extrusion";

        // First match is in segment b, which is the first match of the Computer turn.
        var computerTurn = view.Turns.Single(turn => turn.SpeakerId == "computer-1");
        var youTurn = view.Turns.Last();
        Assert.Equal(0, computerTurn.HighlightIndex);
        Assert.Equal(TranscriptSegmentViewModel.NoCurrentMatch, youTurn.HighlightIndex);

        // Third match: segment e, the second match inside the last paragraph ("delta extrusion epsilon extrusion").
        view.NextSearchResultCommand.Execute(null);
        view.NextSearchResultCommand.Execute(null);
        Assert.Equal(TranscriptSegmentViewModel.NoCurrentMatch, computerTurn.HighlightIndex);
        Assert.Equal(1, youTurn.HighlightIndex);
        Assert.True(view.Segments[4].IsCurrentMatch);
        Assert.Equal(0, view.Segments[4].HighlightIndex);
        Assert.Equal(TranscriptSegmentViewModel.NoCurrentMatch, view.Segments[1].HighlightIndex);
    }

    [Fact]
    public async Task SearchQuery_IsTheTrimmedSearchText()
    {
        await using var fixture = await CreateAsync();

        fixture.ViewModel.SearchText = "  extrusion ";

        Assert.Equal("extrusion", fixture.ViewModel.SearchQuery);
    }

    // ---- Click to edit --------------------------------------------------------------------------------

    [Fact]
    public async Task BeginEditSelected_OpensTheSelectedParagraphOrSegmentForThatView()
    {
        await using var fixture = await CreateAsync();
        var view = fixture.ViewModel;
        view.SelectedTranscriptSegment = view.Segments[3];
        Assert.NotNull(view.SelectedTurn);

        view.BeginEditSelectedCommand.Execute(null);

        Assert.True(view.SelectedTurn!.IsEditing);
        Assert.Single(view.Turns, turn => turn.IsEditing);
        Assert.DoesNotContain(view.Segments, segment => segment.IsEditing);

        view.SelectedTurn.EndEditCommand.Execute(null);
        Assert.DoesNotContain(view.Turns, turn => turn.IsEditing);

        view.IsSpeakerView = false;
        view.BeginEditSelectedCommand.Execute(null);
        Assert.True(view.SelectedTranscriptSegment!.IsEditing);
        Assert.DoesNotContain(view.Turns, turn => turn.IsEditing);
    }

    [Fact]
    public async Task EditingAParagraph_KeepsSpeakersTimingsAndOriginalText()
    {
        await using var fixture = await CreateAsync();
        var view = fixture.ViewModel;
        var turn = view.Turns.Single(candidate => candidate.SpeakerId == "computer-1");
        turn.BeginEditCommand.Execute(null);

        turn.Text = "beta extrusion rewritten";

        Assert.Equal("computer-1", view.Segments[1].SpeakerId);
        Assert.Equal("computer-1", view.Segments[2].SpeakerId);
        Assert.Equal("beta extrusion", view.Segments[1].Segment.OriginalText);
        Assert.Equal(S(3), view.Segments[1].Segment.Start);
        Assert.True(view.HasEdits);
        Assert.True(view.ShowViewOriginalChip);
    }
}
