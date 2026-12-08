using WhisperDesk.App.Controls;

namespace WhisperDesk.Tests;

public sealed class HighlightSplitterTests
{
    private static string[] Render(string text, string? query) =>
        HighlightSplitter.Split(text, query)
            .Select(span => string.Concat(span.IsMatch ? "[" : string.Empty, text.AsSpan(span.Start, span.Length), span.IsMatch ? "]" : string.Empty))
            .ToArray();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyOrBlankQueryReturnsTheWholeTextAsOnePlainSpan(string? query)
    {
        var spans = HighlightSplitter.Split("they do aluminum extrusion", query);

        var span = Assert.Single(spans);
        Assert.Equal(new HighlightSpan(0, 26, -1), span);
        Assert.False(span.IsMatch);
    }

    [Fact]
    public void EmptyTextReturnsNoSpans()
    {
        Assert.Empty(HighlightSplitter.Split(string.Empty, "x"));
        Assert.Empty(HighlightSplitter.Split(null, "x"));
    }

    [Fact]
    public void MatchingIgnoresCaseAndKeepsTheOriginalCasing()
    {
        Assert.Equal(["they do ", "[Aluminum]", " extrusion"], Render("they do Aluminum extrusion", "aLUMINUM"));
    }

    [Fact]
    public void EveryOccurrenceIsAMatchNumberedLeftToRight()
    {
        var spans = HighlightSplitter.Split("cat, Cat and CAT", "cat");

        Assert.Equal([0, 1, 2], spans.Where(span => span.IsMatch).Select(span => span.MatchIndex));
        Assert.Equal(["[cat]", ", ", "[Cat]", " and ", "[CAT]"], Render("cat, Cat and CAT", "cat"));
    }

    [Fact]
    public void OverlappingOccurrencesAreNotDoubleCounted()
    {
        // "aa" occurs at 0 and 1 in "aaa"; the second would overlap the first, so there is one match.
        Assert.Equal(["[aa]", "a"], Render("aaa", "aa"));
        Assert.Equal(["[aa]", "[aa]"], Render("aaaa", "aa"));
    }

    [Fact]
    public void PunctuationInTheQueryIsLiteralNotAPattern()
    {
        Assert.Equal(["cost is ", "[$5.00]", " (approx)"], Render("cost is $5.00 (approx)", "$5.00"));
        Assert.Equal(["a", "[.]", "b a", "[.]", "b"], Render("a.b a.b", "."));
        Assert.Equal(["x ", "[(y]", ")"], Render("x (y)", "(y"));
    }

    [Fact]
    public void ANonMatchingQueryReturnsOnePlainSpan()
    {
        var spans = HighlightSplitter.Split("nothing here", "zzz");

        Assert.Equal(new HighlightSpan(0, 12, -1), Assert.Single(spans));
    }

    [Fact]
    public void SpansTileTheTextWithoutGapsOrOverlap()
    {
        const string text = "alpha beta alpha gamma ALPHA";
        var spans = HighlightSplitter.Split(text, "alpha");

        var position = 0;
        foreach (var span in spans)
        {
            Assert.Equal(position, span.Start);
            position += span.Length;
        }

        Assert.Equal(text.Length, position);
    }

    [Fact]
    public void MatchAtTheStartAndEndProducesNoEmptySpans()
    {
        var spans = HighlightSplitter.Split("ab", "ab");

        Assert.Equal(new HighlightSpan(0, 2, 0), Assert.Single(spans));
        Assert.All(HighlightSplitter.Split("xaby", "ab"), span => Assert.True(span.Length > 0));
    }

    [Fact]
    public void TheCurrentMatchIsIdentifiedByItsIndexNotItsPosition()
    {
        var spans = HighlightSplitter.Split("one two one two one", "one");

        // The splitter reports 0, 1, 2; the HighlightedText attached property compares CurrentIndex to these.
        Assert.Equal(2, spans.Where(span => span.IsMatch).Max(span => span.MatchIndex));
        Assert.Equal(3, spans.Count(span => span.IsMatch));
    }
}
