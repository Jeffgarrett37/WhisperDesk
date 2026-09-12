using WhisperDesk.Transcription.Search;

namespace WhisperDesk.Tests;

public sealed class TranscriptSearchTests
{
    [Fact]
    public void Find_CountsMatchingSegmentsCaseInsensitively()
    {
        var segments = new[]
        {
            new IndexedSegment("a", TimeSpan.FromSeconds(0), "Hello world"),
            new IndexedSegment("b", TimeSpan.FromSeconds(5), "Another WORLD event"),
            new IndexedSegment("c", TimeSpan.FromSeconds(10), "Nothing here"),
        };

        var hit = TranscriptSearch.Find("rec-1", segments, "world");

        Assert.NotNull(hit);
        Assert.Equal("rec-1", hit!.RecordingId);
        Assert.Equal(2, hit.MatchCount);
        Assert.Equal(TimeSpan.FromSeconds(0), hit.FirstMatchStart);
    }

    [Fact]
    public void Find_NoMatch_ReturnsNull()
    {
        var segments = new[] { new IndexedSegment("a", TimeSpan.Zero, "Hello world") };

        Assert.Null(TranscriptSearch.Find("rec-1", segments, "goodbye"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Find_BlankQuery_ReturnsNull(string query)
    {
        var segments = new[] { new IndexedSegment("a", TimeSpan.Zero, "Hello world") };

        Assert.Null(TranscriptSearch.Find("rec-1", segments, query));
    }

    [Fact]
    public void Find_NoSegments_ReturnsNull()
    {
        Assert.Null(TranscriptSearch.Find("rec-1", [], "hello"));
    }

    [Fact]
    public void Find_UsesFirstMatchTimestampInTimeOrderNotEarliestSegment()
    {
        var segments = new[]
        {
            new IndexedSegment("a", TimeSpan.FromSeconds(0), "Nothing here"),
            new IndexedSegment("b", TimeSpan.FromSeconds(7), "Found it here"),
        };

        var hit = TranscriptSearch.Find("rec-1", segments, "found");

        Assert.Equal(TimeSpan.FromSeconds(7), hit!.FirstMatchStart);
        Assert.Equal(1, hit.MatchCount);
    }

    [Fact]
    public void MakeSnippet_AddsEllipsesOnBothTrimmedEnds()
    {
        var text = new string('a', 60) + "NEEDLE" + new string('b', 60);

        var snippet = TranscriptSearch.MakeSnippet(text, 60, "NEEDLE".Length, context: 10);

        Assert.StartsWith("…", snippet);
        Assert.EndsWith("…", snippet);
        Assert.Contains("NEEDLE", snippet);
    }

    [Fact]
    public void MakeSnippet_NoEllipsisWhenMatchNearTextBoundaries()
    {
        var text = "NEEDLE at the start";

        var snippet = TranscriptSearch.MakeSnippet(text, 0, "NEEDLE".Length, context: 40);

        Assert.False(snippet.StartsWith('…'));
        Assert.False(snippet.EndsWith('…'));
        Assert.Equal(text, snippet);
    }

    [Fact]
    public void MakeSnippet_CollapsesLineBreaksToSpaces()
    {
        var text = "line one\nNEEDLE\r\nline three";
        var matchIndex = text.IndexOf("NEEDLE", StringComparison.Ordinal);

        var snippet = TranscriptSearch.MakeSnippet(text, matchIndex, "NEEDLE".Length, context: 40);

        Assert.DoesNotContain('\n', snippet);
        Assert.DoesNotContain('\r', snippet);
        Assert.Contains("NEEDLE", snippet);
    }
}
