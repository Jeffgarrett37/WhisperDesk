using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Tests;

public sealed class RecordingLibraryQueryTests
{
    [Fact]
    public void Apply_FiltersByNameCaseInsensitively()
    {
        var recordings = new[]
        {
            CreateItem("Weekly Standup", DateTimeOffset.Now),
            CreateItem("Sprint Planning", DateTimeOffset.Now.AddMinutes(-1)),
            CreateItem("standup notes", DateTimeOffset.Now.AddMinutes(-2)),
        };

        var result = RecordingLibraryQuery.Apply(recordings, "STANDUP", RecordingSortOrder.Newest);

        Assert.Equal(2, result.Count);
        Assert.All(result, item => Assert.Contains("standup", item.DisplayName, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Apply_WhitespaceOrNullSearch_ReturnsAllRecordings(string? search)
    {
        var recordings = new[]
        {
            CreateItem("A", DateTimeOffset.Now),
            CreateItem("B", DateTimeOffset.Now.AddMinutes(-1)),
        };

        var result = RecordingLibraryQuery.Apply(recordings, search, RecordingSortOrder.Newest);

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void Apply_NewestFirst_OrdersDescendingByCreatedAt()
    {
        var older = CreateItem("Older", DateTimeOffset.Now.AddHours(-2));
        var newer = CreateItem("Newer", DateTimeOffset.Now);

        var result = RecordingLibraryQuery.Apply([older, newer], null, RecordingSortOrder.Newest);

        Assert.Equal(newer, result[0]);
        Assert.Equal(older, result[1]);
    }

    [Fact]
    public void Apply_OldestFirst_OrdersAscendingByCreatedAt()
    {
        var older = CreateItem("Older", DateTimeOffset.Now.AddHours(-2));
        var newer = CreateItem("Newer", DateTimeOffset.Now);

        var result = RecordingLibraryQuery.Apply([newer, older], null, RecordingSortOrder.Oldest);

        Assert.Equal(older, result[0]);
        Assert.Equal(newer, result[1]);
    }

    [Fact]
    public void Apply_SelectedTags_AnyOfMatchesRecordingsWithAnySelectedTag()
    {
        var interview = CreateItem("Interview One", DateTimeOffset.Now, tags: ["Interview"]);
        var podcast = CreateItem("Podcast One", DateTimeOffset.Now.AddMinutes(-1), tags: ["Podcast"]);
        var meeting = CreateItem("Meeting One", DateTimeOffset.Now.AddMinutes(-2), tags: ["Meeting"]);

        var result = RecordingLibraryQuery.Apply(
            [interview, podcast, meeting],
            null,
            RecordingSortOrder.Newest,
            selectedTags: ["Interview", "Podcast"]);

        Assert.Equal(2, result.Count);
        Assert.Contains(interview, result);
        Assert.Contains(podcast, result);
    }

    [Fact]
    public void Apply_NoSelectedTags_ReturnsAllRecordings()
    {
        var interview = CreateItem("Interview One", DateTimeOffset.Now, tags: ["Interview"]);
        var untagged = CreateItem("Untagged", DateTimeOffset.Now.AddMinutes(-1));

        var result = RecordingLibraryQuery.Apply([interview, untagged], null, RecordingSortOrder.Newest, selectedTags: []);

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void Apply_TranscriptMatchIds_OrsWithNameMatch()
    {
        var nameMatch = CreateItem("Weekly Standup", DateTimeOffset.Now);
        var transcriptMatch = CreateItem("Random Title", DateTimeOffset.Now.AddMinutes(-1));
        var neither = CreateItem("Something Else", DateTimeOffset.Now.AddMinutes(-2));

        var result = RecordingLibraryQuery.Apply(
            [nameMatch, transcriptMatch, neither],
            "standup",
            RecordingSortOrder.Newest,
            transcriptMatchIds: new HashSet<string> { transcriptMatch.Metadata.Id });

        Assert.Equal(2, result.Count);
        Assert.Contains(nameMatch, result);
        Assert.Contains(transcriptMatch, result);
        Assert.DoesNotContain(neither, result);
    }

    [Fact]
    public void Apply_TagsAndQuery_Combine()
    {
        var matchesBoth = CreateItem("Interview about cats", DateTimeOffset.Now, tags: ["Interview"]);
        var matchesTagOnly = CreateItem("Podcast", DateTimeOffset.Now.AddMinutes(-1), tags: ["Interview"]);
        var matchesQueryOnly = CreateItem("Interview about dogs", DateTimeOffset.Now.AddMinutes(-2), tags: ["Podcast"]);

        var result = RecordingLibraryQuery.Apply(
            [matchesBoth, matchesTagOnly, matchesQueryOnly],
            "interview",
            RecordingSortOrder.Newest,
            selectedTags: ["Interview"]);

        Assert.Single(result);
        Assert.Equal(matchesBoth, result[0]);
    }

    private static RecordingCatalogItem CreateItem(string name, DateTimeOffset createdAt, IReadOnlyList<string>? tags = null) => new(
        $"C:\\recordings\\{name}",
        new RecordingMetadata
        {
            Id = Guid.NewGuid().ToString("N"),
            CreatedAt = createdAt,
            Name = name,
            State = RecordingState.Completed,
            Microphone = new MicrophoneMetadata { Enabled = true },
            ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
            Tags = tags is null ? [] : [.. tags],
        });
}
