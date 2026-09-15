using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Speech;

namespace WhisperDesk.Tests;

public sealed class TranscriptCleanerTests
{
    private static TranscriptSegment Segment(string id, double startSeconds, double endSeconds, string text) => new()
    {
        Id = id,
        Source = TranscriptSource.You,
        Start = TimeSpan.FromSeconds(startSeconds),
        End = TimeSpan.FromSeconds(endSeconds),
        OriginalText = text,
        Text = text,
    };

    [Fact]
    public void Clean_StubSegment_IsDropped()
    {
        var segments = new List<TranscriptSegment>
        {
            Segment("1", 0, 0.05, "Hi"),
            Segment("2", 1, 2, "Real speech here."),
        };

        var result = TranscriptCleaner.Clean(segments, null, out var report);

        var survivor = Assert.Single(result);
        Assert.Equal("2", survivor.Id);
        Assert.Equal(1, report.Stubs);
        Assert.Equal(0, report.Duplicates);
        Assert.Equal(0, report.Repeats);
        Assert.Equal(0, report.SilencePhrases);
        Assert.Equal(1, report.Dropped);
    }

    [Fact]
    public void Clean_AdjacentDuplicateWithinWindow_IsDropped()
    {
        var segments = new List<TranscriptSegment>
        {
            Segment("1", 0, 1, "Four point five and eight."),
            Segment("2", 1.1, 1.3, "Four point five and eight."),
            Segment("3", 5, 6, "Different text entirely."),
        };

        var result = TranscriptCleaner.Clean(segments, null, out var report);

        Assert.Equal(["1", "3"], result.Select(s => s.Id));
        Assert.Equal(1, report.Duplicates);
        Assert.Equal(0, report.Stubs);
    }

    [Fact]
    public void Clean_DuplicateTextOutsideWindow_IsKeptAsARunOfTwo()
    {
        var segments = new List<TranscriptSegment>
        {
            Segment("1", 0, 1, "Thank you."),
            Segment("2", 5, 6, "Thank you."),
        };

        var result = TranscriptCleaner.Clean(segments, null, out var report);

        Assert.Equal(2, result.Count);
        Assert.Equal(0, report.Duplicates);
        Assert.Equal(0, report.Repeats);
    }

    [Fact]
    public void Clean_RunOfThreeIdenticalSegments_CollapsesToFirst()
    {
        var segments = new List<TranscriptSegment>
        {
            Segment("1", 0, 1, "I think it's a little bit more."),
            Segment("2", 2, 3, "I think it's a little bit more."),
            Segment("3", 4, 5, "I think it's a little bit more."),
            Segment("4", 10, 11, "Something else."),
        };

        var result = TranscriptCleaner.Clean(segments, null, out var report);

        Assert.Equal(["1", "4"], result.Select(s => s.Id));
        Assert.Equal(2, report.Repeats);
    }

    [Fact]
    public void Clean_StubRemovedBeforeDuplicateCheck_ChangesWhichSegmentTheDuplicateWindowComparesAgainst()
    {
        // If the stub between segments 1 and 3 were not removed before the duplicate check ran,
        // segment 3 would be compared against the stub's different text and survive. Because stub
        // removal runs first, segment 3 is compared against segment 1's identical text instead and
        // is dropped as a duplicate.
        var segments = new List<TranscriptSegment>
        {
            Segment("1", 0, 1, "Thank you."),
            Segment("2", 1.02, 1.07, "Different filler junk"),
            Segment("3", 1.1, 1.3, "Thank you."),
        };

        var result = TranscriptCleaner.Clean(segments, null, out var report);

        Assert.Equal(1, report.Stubs);
        Assert.Equal(1, report.Duplicates);
        var survivor = Assert.Single(result);
        Assert.Equal("1", survivor.Id);
    }

    [Fact]
    public void Clean_BlocklistPhrase_KeptWhenSpeechSpansIsNull()
    {
        var segments = new List<TranscriptSegment> { Segment("1", 0, 1, "Thank you.") };

        var result = TranscriptCleaner.Clean(segments, null, out var report);

        Assert.Single(result);
        Assert.Equal(0, report.SilencePhrases);
    }

    [Fact]
    public void Clean_BlocklistPhrase_KeptWhenASpeechSpanOverlaps()
    {
        var segments = new List<TranscriptSegment> { Segment("1", 5, 6, "Thank you.") };
        var spans = new List<SpeechSpan> { new(TimeSpan.FromSeconds(4.5), TimeSpan.FromSeconds(6.5)) };

        var result = TranscriptCleaner.Clean(segments, spans, out var report);

        Assert.Single(result);
        Assert.Equal(0, report.SilencePhrases);
    }

    [Fact]
    public void Clean_GenuineThankYouInsideSpeech_Survives()
    {
        var segments = new List<TranscriptSegment> { Segment("1", 10, 10.8, "Thank you.") };
        var spans = new List<SpeechSpan> { new(TimeSpan.FromSeconds(9.9), TimeSpan.FromSeconds(11)) };

        var result = TranscriptCleaner.Clean(segments, spans, out var report);

        var survivor = Assert.Single(result);
        Assert.Equal("Thank you.", survivor.Text);
        Assert.Equal(0, report.SilencePhrases);
    }

    [Fact]
    public void Clean_ThankYouOutsideSpeech_IsDropped()
    {
        var segments = new List<TranscriptSegment> { Segment("1", 30, 30.8, "Thank you.") };
        var spans = new List<SpeechSpan> { new(TimeSpan.Zero, TimeSpan.FromSeconds(5)) };

        var result = TranscriptCleaner.Clean(segments, spans, out var report);

        Assert.Empty(result);
        Assert.Equal(1, report.SilencePhrases);
    }

    [Fact]
    public void Clean_ReportCounts_ReflectEachRuleIndependently()
    {
        var segments = new List<TranscriptSegment>
        {
            Segment("stub", 0, 0.05, "Hi"),
            Segment("real1", 1, 2, "Hello there."),
            Segment("dup", 2.1, 2.3, "Hello there."),
            Segment("repeatA", 10, 11, "I think it's a little bit more."),
            Segment("repeatB", 12, 13, "I think it's a little bit more."),
            Segment("repeatC", 14, 15, "I think it's a little bit more."),
            Segment("silence", 30, 30.5, "Thank you."),
            Segment("real2", 40, 41, "Goodbye now."),
        };
        var spans = new List<SpeechSpan>
        {
            new(TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(2.4)),
            new(TimeSpan.FromSeconds(9.9), TimeSpan.FromSeconds(15.1)),
            new(TimeSpan.FromSeconds(39.9), TimeSpan.FromSeconds(41.1)),
        };

        var result = TranscriptCleaner.Clean(segments, spans, out var report);

        Assert.Equal(1, report.Stubs);
        Assert.Equal(1, report.Duplicates);
        Assert.Equal(2, report.Repeats);
        Assert.Equal(1, report.SilencePhrases);
        Assert.Equal(5, report.Dropped);
        Assert.Equal(["real1", "repeatA", "real2"], result.Select(s => s.Id));
    }

    [Fact]
    public void Clean_PreservesOriginalOrderOfSurvivors()
    {
        var segments = new List<TranscriptSegment>
        {
            Segment("a", 0, 1, "Alpha."),
            Segment("b", 5, 6, "Bravo."),
            Segment("c", 10, 11, "Charlie."),
        };

        var result = TranscriptCleaner.Clean(segments, null, out _);

        Assert.Equal(["a", "b", "c"], result.Select(s => s.Id));
    }

    [Fact]
    public void Clean_DoesNotMutateSurvivingSegments()
    {
        var segment = Segment("1", 0, 1, "Hello there.");
        segment.Text = "Hello there. (edited)";

        var result = TranscriptCleaner.Clean([segment], null, out _);

        var survivor = Assert.Single(result);
        Assert.Same(segment, survivor);
        Assert.Equal("1", survivor.Id);
        Assert.Equal("Hello there.", survivor.OriginalText);
        Assert.Equal("Hello there. (edited)", survivor.Text);
    }
}
