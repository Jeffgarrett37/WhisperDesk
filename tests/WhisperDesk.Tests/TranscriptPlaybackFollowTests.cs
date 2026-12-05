using System.ComponentModel;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Tests;

/// <summary>
/// The playing-row state the transcript reading view highlights and follows: which segment and
/// paragraph contain the playback position, when that is allowed to raise change notifications, and
/// how following pauses and resumes.
/// </summary>
public sealed class TranscriptPlaybackFollowTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>
    /// Two paragraphs: "You" says A (1-3 s) and B (3-5 s), then "Computer" says C (8-10 s) and D (10-12 s),
    /// leaving a silent gap between 5 s and 8 s.
    /// </summary>
    private static Transcript TwoTurnTranscript(string recordingId)
    {
        TranscriptSegment Segment(string id, TranscriptSource source, double start, double end) => new()
        {
            Id = id,
            Source = source,
            Start = S(start),
            End = S(end),
            OriginalText = $"text {id}",
            Text = $"text {id}",
        };

        var transcript = new Transcript
        {
            RecordingId = recordingId,
            GeneratedAt = DateTimeOffset.Now,
            Language = "auto",
            Status = TranscriptStatus.Complete,
            Segments =
            [
                Segment("A", TranscriptSource.You, 1, 3),
                Segment("B", TranscriptSource.You, 3, 5),
                Segment("C", TranscriptSource.Computer, 8, 10),
                Segment("D", TranscriptSource.Computer, 10, 12),
            ],
        };
        TranscriptSpeakers.EnsureConsistent(transcript);
        return transcript;
    }

    private static async Task<TranscriptionViewModelTests.Fixture> CreateAsync()
    {
        var fixture = await TranscriptionViewModelTests.Fixture.CreateWithTranscriptAsync();
        fixture.ViewModel.Transcript = TwoTurnTranscript(fixture.Recording.Metadata.Id);
        return fixture;
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(0.999, null)]
    [InlineData(1, "A")]
    [InlineData(2.9, "A")]
    [InlineData(3, "B")]
    [InlineData(6.5, "B")]
    [InlineData(7.999, "B")]
    [InlineData(8, "C")]
    [InlineData(10, "D")]
    [InlineData(500, "D")]
    public async Task UpdatePlaybackPosition_ResolvesTheLastSegmentThatHasStarted(double seconds, string? expectedId)
    {
        await using var fixture = await CreateAsync();

        fixture.ViewModel.UpdatePlaybackPosition(S(seconds), isPlaying: true);

        Assert.Equal(expectedId, fixture.ViewModel.PlayingSegment?.Id);
        Assert.Equal(expectedId is null ? 0 : 1, fixture.ViewModel.Segments.Count(segment => segment.IsPlaying));
        Assert.Equal(expectedId is null ? 0 : 1, fixture.ViewModel.Turns.Count(turn => turn.IsPlaying));
    }

    [Fact]
    public async Task PlayingTurn_IsTheParagraphThatContainsThePlayingSegment()
    {
        await using var fixture = await CreateAsync();

        fixture.ViewModel.UpdatePlaybackPosition(S(4), isPlaying: true);
        Assert.Same(fixture.ViewModel.Turns[0], fixture.ViewModel.PlayingTurn);
        Assert.True(fixture.ViewModel.Turns[0].IsPlaying);

        fixture.ViewModel.UpdatePlaybackPosition(S(11), isPlaying: true);
        Assert.Same(fixture.ViewModel.Turns[1], fixture.ViewModel.PlayingTurn);
        Assert.False(fixture.ViewModel.Turns[0].IsPlaying);
        Assert.True(fixture.ViewModel.Turns[1].IsPlaying);
    }

    [Fact]
    public async Task UpdatePlaybackPosition_WithNoTranscript_DoesNothing()
    {
        await using var fixture = await CreateAsync();
        fixture.ViewModel.Transcript = null;

        fixture.ViewModel.UpdatePlaybackPosition(S(5), isPlaying: true);

        Assert.Null(fixture.ViewModel.PlayingSegment);
        Assert.Null(fixture.ViewModel.PlayingTurn);
        Assert.False(fixture.ViewModel.IsBackToPlayingVisible);
    }

    [Fact]
    public async Task UpdatePlaybackPosition_WithAnEmptyTranscript_DoesNothing()
    {
        await using var fixture = await CreateAsync();
        var empty = TwoTurnTranscript(fixture.Recording.Metadata.Id);
        empty.Segments.Clear();
        fixture.ViewModel.Transcript = empty;

        fixture.ViewModel.UpdatePlaybackPosition(S(5), isPlaying: true);

        Assert.Null(fixture.ViewModel.PlayingSegment);
    }

    [Fact]
    public async Task Ticks_InsideTheSameSegment_RaiseNoPropertyChanged()
    {
        await using var fixture = await CreateAsync();
        fixture.ViewModel.UpdatePlaybackPosition(S(1), isPlaying: true);
        var raised = new List<string>();
        void Record(object? sender, PropertyChangedEventArgs e) => raised.Add($"{sender?.GetType().Name}.{e.PropertyName}");
        fixture.ViewModel.PropertyChanged += Record;
        foreach (var segment in fixture.ViewModel.Segments)
        {
            segment.PropertyChanged += Record;
        }

        foreach (var turn in fixture.ViewModel.Turns)
        {
            turn.PropertyChanged += Record;
        }

        var rowChanges = 0;
        fixture.ViewModel.PlayingRowChanged += (_, _) => rowChanges++;

        // 25 ticks a second for the whole of segment A.
        for (var milliseconds = 1_000; milliseconds < 2_990; milliseconds += 40)
        {
            fixture.ViewModel.UpdatePlaybackPosition(TimeSpan.FromMilliseconds(milliseconds), isPlaying: true);
        }

        Assert.Empty(raised);
        Assert.Equal(0, rowChanges);
    }

    [Fact]
    public async Task CrossingASegmentBoundary_RaisesPlayingRowChangedOnce()
    {
        await using var fixture = await CreateAsync();
        fixture.ViewModel.UpdatePlaybackPosition(S(2), isPlaying: true);
        var rowChanges = 0;
        fixture.ViewModel.PlayingRowChanged += (_, _) => rowChanges++;

        fixture.ViewModel.UpdatePlaybackPosition(S(2.5), isPlaying: true);
        fixture.ViewModel.UpdatePlaybackPosition(S(3.1), isPlaying: true);
        fixture.ViewModel.UpdatePlaybackPosition(S(3.2), isPlaying: true);

        Assert.Equal(1, rowChanges);
        Assert.Equal("B", fixture.ViewModel.PlayingSegment?.Id);
    }

    [Fact]
    public async Task ReassigningASegmentsSpeaker_ReResolvesThePlayingTurnAgainstTheRebuiltTurns()
    {
        await using var fixture = await CreateAsync();
        fixture.ViewModel.UpdatePlaybackPosition(S(4), isPlaying: true);
        var before = fixture.ViewModel.PlayingTurn;
        Assert.NotNull(before);
        var followed = 0;
        fixture.ViewModel.PlayingRowChanged += (_, _) => followed++;

        // Moving A to the other speaker splits the first paragraph and rebuilds every turn.
        var computerSpeaker = fixture.ViewModel.Speakers.First(speaker => speaker.Id != "you").Id;
        fixture.ViewModel.Segments.First(segment => segment.Id == "A").SpeakerId = computerSpeaker;

        var after = fixture.ViewModel.PlayingTurn;
        Assert.NotNull(after);
        Assert.NotSame(before, after);
        Assert.Contains(after, fixture.ViewModel.Turns);
        Assert.True(after.IsPlaying);
        Assert.Contains(after.Turn.Segments, segment => segment.Id == "B");
        Assert.Equal(1, fixture.ViewModel.Turns.Count(turn => turn.IsPlaying));
        Assert.Equal("B", fixture.ViewModel.PlayingSegment?.Id);
        Assert.True(followed > 0, "the view must be told to follow again after the list was rebuilt");
    }

    [Fact]
    public async Task ReplacingTheTranscriptMidPlayback_ReResolvesAgainstTheNewInstances()
    {
        await using var fixture = await CreateAsync();
        fixture.ViewModel.UpdatePlaybackPosition(S(9), isPlaying: true);
        var oldSegment = fixture.ViewModel.PlayingSegment;

        // A transcription finishing while audio plays swaps in a brand new transcript.
        fixture.ViewModel.Transcript = TwoTurnTranscript(fixture.Recording.Metadata.Id);

        Assert.NotNull(fixture.ViewModel.PlayingSegment);
        Assert.NotSame(oldSegment, fixture.ViewModel.PlayingSegment);
        Assert.Equal("C", fixture.ViewModel.PlayingSegment.Id);
        Assert.Contains(fixture.ViewModel.PlayingSegment, fixture.ViewModel.Segments);
        Assert.True(fixture.ViewModel.PlayingSegment.IsPlaying);
        Assert.Contains(fixture.ViewModel.PlayingTurn!, fixture.ViewModel.Turns);
        Assert.True(fixture.ViewModel.PlayingTurn!.IsPlaying);
    }

    [Fact]
    public async Task OpeningATranscript_DoesNotHighlightARowUntilAudioHasPlayed()
    {
        await using var fixture = await CreateAsync();

        fixture.ViewModel.UpdatePlaybackPosition(TimeSpan.Zero, isPlaying: false);
        fixture.ViewModel.UpdatePlaybackPosition(S(1), isPlaying: false);
        Assert.Null(fixture.ViewModel.PlayingSegment);

        fixture.ViewModel.UpdatePlaybackPosition(S(1), isPlaying: true);
        Assert.Equal("A", fixture.ViewModel.PlayingSegment?.Id);
    }

    [Fact]
    public async Task Pausing_KeepsTheHighlight_AndScrubbingWhilePausedMovesIt()
    {
        await using var fixture = await CreateAsync();
        fixture.ViewModel.UpdatePlaybackPosition(S(4), isPlaying: true);

        fixture.ViewModel.UpdatePlaybackPosition(S(4), isPlaying: false);
        Assert.Equal("B", fixture.ViewModel.PlayingSegment?.Id);

        fixture.ViewModel.UpdatePlaybackPosition(S(9), isPlaying: false);
        Assert.Equal("C", fixture.ViewModel.PlayingSegment?.Id);
    }

    [Fact]
    public async Task Stopping_LeavesTheHighlightOnTheLastRow()
    {
        await using var fixture = await CreateAsync();
        fixture.ViewModel.UpdatePlaybackPosition(S(9), isPlaying: true);

        // Stop resets the service position to zero; the highlight stays on C.
        fixture.ViewModel.NotifyPlaybackStopped();
        fixture.ViewModel.UpdatePlaybackPosition(TimeSpan.Zero, isPlaying: false);

        Assert.Equal("C", fixture.ViewModel.PlayingSegment?.Id);
        Assert.False(fixture.ViewModel.IsPlaybackActive);
    }

    [Fact]
    public async Task IsBackToPlayingVisible_FollowsItsTruthTable()
    {
        await using var fixture = await CreateAsync();
        var viewModel = fixture.ViewModel;

        // No playing row yet.
        viewModel.PauseFollowing();
        Assert.False(viewModel.IsBackToPlayingVisible);

        // Playing row, not following, playing: visible.
        viewModel.UpdatePlaybackPosition(S(2), isPlaying: true);
        Assert.True(viewModel.IsBackToPlayingVisible);

        // Paused: hidden.
        viewModel.UpdatePlaybackPosition(S(2), isPlaying: false);
        Assert.False(viewModel.IsBackToPlayingVisible);

        // Playing and following: hidden.
        viewModel.UpdatePlaybackPosition(S(2.1), isPlaying: true);
        viewModel.ResumeFollowingCommand.Execute(null);
        Assert.False(viewModel.IsBackToPlayingVisible);
    }

    [Fact]
    public async Task ResumeFollowing_ResumesAndAsksTheViewToScroll()
    {
        await using var fixture = await CreateAsync();
        fixture.ViewModel.UpdatePlaybackPosition(S(2), isPlaying: true);
        fixture.ViewModel.PauseFollowing();
        Assert.False(fixture.ViewModel.IsFollowingPlayback);
        var scrollRequests = 0;
        fixture.ViewModel.ScrollToPlayingRequested += (_, _) => scrollRequests++;

        fixture.ViewModel.ResumeFollowingCommand.Execute(null);

        Assert.True(fixture.ViewModel.IsFollowingPlayback);
        Assert.Equal(1, scrollRequests);
    }

    [Fact]
    public async Task IsBackToPlayingVisible_RaisesPropertyChangedWhenFollowingChanges()
    {
        await using var fixture = await CreateAsync();
        fixture.ViewModel.UpdatePlaybackPosition(S(2), isPlaying: true);
        var raised = new List<string?>();
        fixture.ViewModel.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        fixture.ViewModel.PauseFollowing();

        Assert.Contains(nameof(TranscriptionViewModel.IsBackToPlayingVisible), raised);
    }

    [Fact]
    public async Task SeekingFromATimestamp_ResumesFollowingAndMovesTheHighlightAtOnce()
    {
        await using var fixture = await CreateAsync();
        fixture.ViewModel.UpdatePlaybackPosition(S(2), isPlaying: true);
        fixture.ViewModel.PauseFollowing();

        fixture.ViewModel.SeekTurnCommand.Execute(fixture.ViewModel.Turns[1]);

        Assert.True(fixture.ViewModel.IsFollowingPlayback);
        Assert.Equal(S(8), fixture.Playback.LastSeek);
        Assert.Equal("C", fixture.ViewModel.PlayingSegment?.Id);

        fixture.ViewModel.PauseFollowing();
        fixture.ViewModel.SeekSegmentCommand.Execute(fixture.ViewModel.Segments.First(segment => segment.Id == "B"));

        Assert.True(fixture.ViewModel.IsFollowingPlayback);
        Assert.Equal("B", fixture.ViewModel.PlayingSegment?.Id);
    }

    [Fact]
    public async Task SearchHighlighting_IsIndependentOfThePlayingRow()
    {
        await using var fixture = await CreateAsync();
        fixture.ViewModel.SearchText = "text C";
        var selected = fixture.ViewModel.SelectedTurn;

        fixture.ViewModel.UpdatePlaybackPosition(S(2), isPlaying: true);

        Assert.Same(selected, fixture.ViewModel.SelectedTurn);
        Assert.True(fixture.ViewModel.Segments.First(segment => segment.Id == "C").IsMatch);
        Assert.False(fixture.ViewModel.Segments.First(segment => segment.Id == "C").IsPlaying);
        Assert.True(fixture.ViewModel.Segments.First(segment => segment.Id == "A").IsPlaying);
    }
}
