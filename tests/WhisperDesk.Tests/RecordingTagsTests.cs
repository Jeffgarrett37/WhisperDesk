using WhisperDesk.Core.Models;

namespace WhisperDesk.Tests;

public sealed class RecordingTagsTests
{
    [Fact]
    public void Normalize_TrimsWhitespace()
    {
        var result = RecordingTags.Normalize(["  Interview  "]);

        Assert.Equal(["Interview"], result);
    }

    [Fact]
    public void Normalize_CollapsesInternalWhitespace()
    {
        var result = RecordingTags.Normalize(["Voice    note\t here"]);

        Assert.Equal(["Voice note here"], result);
    }

    [Fact]
    public void Normalize_DropsEmptyAndWhitespaceOnlyAndNullTags()
    {
        var result = RecordingTags.Normalize(["", "   ", null, "Interview"]);

        Assert.Equal(["Interview"], result);
    }

    [Fact]
    public void Normalize_DeduplicatesCaseInsensitivelyKeepingFirstSeenCasingAndOrder()
    {
        var result = RecordingTags.Normalize(["Interview", "podcast", "INTERVIEW", "Podcast", "Meeting"]);

        Assert.Equal(["Interview", "podcast", "Meeting"], result);
    }

    [Fact]
    public void Normalize_CapsAt40Characters()
    {
        var longTag = new string('a', 50);

        var result = RecordingTags.Normalize([longTag]);

        Assert.Single(result);
        Assert.Equal(new string('a', 40), result[0]);
    }

    [Fact]
    public void Normalize_PreservesInsertionOrder()
    {
        var result = RecordingTags.Normalize(["Zebra", "Apple", "Mango"]);

        Assert.Equal(["Zebra", "Apple", "Mango"], result);
    }

    [Fact]
    public void ContainsAny_IsCaseInsensitive()
    {
        Assert.True(RecordingTags.ContainsAny(["Interview"], ["interview"]));
        Assert.True(RecordingTags.ContainsAny(["Interview", "Podcast"], ["PODCAST"]));
        Assert.False(RecordingTags.ContainsAny(["Interview"], ["Meeting"]));
    }

    [Fact]
    public void ContainsAny_EmptySelectionOrTags_ReturnsFalse()
    {
        Assert.False(RecordingTags.ContainsAny(["Interview"], []));
        Assert.False(RecordingTags.ContainsAny([], ["Interview"]));
    }

    [Fact]
    public void Summarize_CountsAndKeepsFirstSeenCasing_SortedByName()
    {
        var recordings = new[]
        {
            CreateItem(["Interview", "Podcast"]),
            CreateItem(["interview"]),
            CreateItem(["Meeting"]),
        };

        var summary = RecordingTags.Summarize(recordings);

        Assert.Equal([("Interview", 2), ("Meeting", 1), ("Podcast", 1)], summary);
    }

    [Fact]
    public void Rename_KeepsThePositionAndIsCaseInsensitive()
    {
        var result = RecordingTags.Rename(["Alpha", "interview", "Omega"], "Interview", "Talk");

        Assert.Equal(["Alpha", "Talk", "Omega"], result);
    }

    [Fact]
    public void Rename_ToAnExistingTag_MergesIntoOneCopyAtTheEarlierPosition()
    {
        Assert.Equal(["Meeting"], RecordingTags.Rename(["Meet", "meeting"], "Meet", "Meeting"));
        Assert.Equal(["Meeting", "Other"], RecordingTags.Rename(["Meeting", "Other", "Meet"], "Meet", "Meeting"));
    }

    [Fact]
    public void Rename_NormalizesTheNewNameAndLeavesUnrelatedListsAlone()
    {
        Assert.Equal(["New name"], RecordingTags.Rename(["Old"], "Old", "  New   name "));
        Assert.Equal(["A", "B"], RecordingTags.Rename(["A", "B"], "Missing", "X"));
        Assert.Equal([new string('x', RecordingTags.MaxTagLength)], RecordingTags.Rename(["Old"], "Old", new string('x', 60)));
    }

    [Fact]
    public void Remove_DropsTheTagCaseInsensitivelyKeepingOrder()
    {
        Assert.Equal(["A", "C"], RecordingTags.Remove(["A", "interview", "C"], "Interview"));
        Assert.Equal(["A"], RecordingTags.Remove(["A"], "Missing"));
        Assert.Empty(RecordingTags.Remove(["Only"], "only"));
    }

    [Fact]
    public void Summarize_NoRecordings_ReturnsEmpty()
    {
        Assert.Empty(RecordingTags.Summarize([]));
    }

    private static RecordingCatalogItem CreateItem(IReadOnlyList<string> tags) => new(
        $"C:\\recordings\\{Guid.NewGuid():N}",
        new RecordingMetadata
        {
            Id = Guid.NewGuid().ToString("N"),
            CreatedAt = DateTimeOffset.Now,
            State = RecordingState.Completed,
            Microphone = new MicrophoneMetadata { Enabled = true },
            ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
            Tags = [.. tags],
        });
}
