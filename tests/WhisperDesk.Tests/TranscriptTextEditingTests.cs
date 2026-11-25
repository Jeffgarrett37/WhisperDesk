using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Tests;

public sealed class TranscriptTextEditingTests
{
    [Fact]
    public void ApplyTurnEdit_CorrectionInsideOneSegment_LeavesTheOtherSegmentAlone()
    {
        var segments = Build("Hello there", "General Kenobi");

        var changed = TranscriptTextEditing.ApplyTurnEdit(segments, "Hello there Generous Kenobi");

        Assert.True(changed);
        Assert.Equal("Hello there", segments[0].Text);
        Assert.Equal("Generous Kenobi", segments[1].Text);
    }

    [Fact]
    public void ApplyTurnEdit_RedactingAName_OnlyRewritesTheSegmentThatHeldIt()
    {
        var segments = Build("My number is 555 0134", "Call me after six");

        var changed = TranscriptTextEditing.ApplyTurnEdit(segments, "My number is [redacted] Call me after six");

        Assert.True(changed);
        Assert.Equal("My number is [redacted]", segments[0].Text);
        Assert.Equal("Call me after six", segments[1].Text);
    }

    [Fact]
    public void ApplyTurnEdit_EditSpanningASegmentBoundary_MergesIntoTheEarlierSegment()
    {
        var segments = Build("Hello there", "General Kenobi");

        var changed = TranscriptTextEditing.ApplyTurnEdit(segments, "Hello Kenobi");

        Assert.True(changed);
        Assert.Equal("Hello Kenobi", string.Join(' ', segments.Select(segment => segment.Text).Where(text => text.Length > 0)).Trim());
        Assert.Equal(string.Empty, segments[1].Text);
    }

    [Fact]
    public void ApplyTurnEdit_ClearingTheParagraph_EmptiesEverySegment()
    {
        var segments = Build("Hello there", "General Kenobi");

        var changed = TranscriptTextEditing.ApplyTurnEdit(segments, string.Empty);

        Assert.True(changed);
        Assert.All(segments, segment => Assert.Equal(string.Empty, segment.Text));
    }

    [Fact]
    public void ApplyTurnEdit_AppendingAtTheEnd_ExtendsTheLastSegment()
    {
        var segments = Build("Hello there", "General Kenobi");

        var changed = TranscriptTextEditing.ApplyTurnEdit(segments, "Hello there General Kenobi!");

        Assert.True(changed);
        Assert.Equal("Hello there", segments[0].Text);
        Assert.Equal("General Kenobi!", segments[1].Text);
    }

    [Fact]
    public void ApplyTurnEdit_UnchangedParagraph_ReportsNoChange()
    {
        var segments = Build("Hello there", "General Kenobi");

        Assert.False(TranscriptTextEditing.ApplyTurnEdit(segments, "Hello there General Kenobi"));
        Assert.Equal("Hello there", segments[0].Text);
        Assert.Equal("General Kenobi", segments[1].Text);
    }

    [Fact]
    public void ApplyTurnEdit_NeverTouchesOriginalTextOrTiming()
    {
        var segments = Build("Hello there", "General Kenobi");

        TranscriptTextEditing.ApplyTurnEdit(segments, "Hello there Generous Kenobi");

        Assert.Equal("Hello there", segments[0].OriginalText);
        Assert.Equal("General Kenobi", segments[1].OriginalText);
        Assert.Equal(TimeSpan.Zero, segments[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(4), segments[1].End);
    }

    [Fact]
    public void ApplyTurnEdit_EverySegmentAlreadyBlank_WritesIntoTheFirstSegment()
    {
        var segments = Build(string.Empty, string.Empty);

        var changed = TranscriptTextEditing.ApplyTurnEdit(segments, "Restored text");

        Assert.True(changed);
        Assert.Equal("Restored text", segments[0].Text);
        Assert.Equal(string.Empty, segments[1].Text);
    }

    [Fact]
    public void ApplyTurnEdit_SkipsBlankSegmentsWhenMappingOffsets()
    {
        var segments = Build("Hello there", string.Empty, "General Kenobi");

        var changed = TranscriptTextEditing.ApplyTurnEdit(segments, "Hello there General Skywalker");

        Assert.True(changed);
        Assert.Equal("Hello there", segments[0].Text);
        Assert.Equal(string.Empty, segments[1].Text);
        Assert.Equal("General Skywalker", segments[2].Text);
    }

    [Fact]
    public void Replace_IsCaseInsensitiveAndCountsEveryOccurrence()
    {
        var result = TranscriptTextEditing.Replace("Jon said, and jon agreed", "jon", "John", out var count);

        Assert.Equal(2, count);
        Assert.Equal("John said, and John agreed", result);
    }

    [Fact]
    public void Replace_ReplacementContainingTheSearchText_IsNotMatchedAgain()
    {
        var result = TranscriptTextEditing.Replace("Jon", "Jon", "Jonathan", out var count);

        Assert.Equal(1, count);
        Assert.Equal("Jonathan", result);
    }

    [Fact]
    public void Replace_EmptyReplacement_DeletesTheMatchedText()
    {
        var result = TranscriptTextEditing.Replace("call 555 0134 today", "555 0134", string.Empty, out var count);

        Assert.Equal(1, count);
        Assert.Equal("call  today", result);
    }

    [Fact]
    public void Replace_NoMatch_ReturnsTheInputUnchanged()
    {
        var result = TranscriptTextEditing.Replace("Hello there", "Kenobi", "Skywalker", out var count);

        Assert.Equal(0, count);
        Assert.Equal("Hello there", result);
    }

    [Fact]
    public void Replace_EmptySearchText_ReturnsTheInputUnchanged()
    {
        var result = TranscriptTextEditing.Replace("Hello there", string.Empty, "x", out var count);

        Assert.Equal(0, count);
        Assert.Equal("Hello there", result);
    }

    [Fact]
    public void ReplaceFirst_ReplacesOnlyTheFirstOccurrence()
    {
        var result = TranscriptTextEditing.ReplaceFirst("jon and Jon", "jon", "John", out var replaced);

        Assert.True(replaced);
        Assert.Equal("John and Jon", result);
    }

    [Fact]
    public void ReplaceFirst_NoMatch_ReportsNotReplaced()
    {
        var result = TranscriptTextEditing.ReplaceFirst("Hello there", "Kenobi", "Skywalker", out var replaced);

        Assert.False(replaced);
        Assert.Equal("Hello there", result);
    }

    private static List<TranscriptSegment> Build(params string[] texts) =>
        [.. texts.Select((text, index) => new TranscriptSegment
        {
            Id = $"seg-{index + 1}",
            Source = TranscriptSource.You,
            Start = TimeSpan.FromSeconds(index * 2),
            End = TimeSpan.FromSeconds((index + 1) * 2),
            OriginalText = text,
            Text = text,
            SpeakerId = "you",
        })];
}
