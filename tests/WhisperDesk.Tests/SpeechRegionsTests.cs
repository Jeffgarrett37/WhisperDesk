using WhisperDesk.Transcription.Speech;

namespace WhisperDesk.Tests;

public sealed class SpeechRegionsTests
{
    [Fact]
    public void Build_EmptyInput_ReturnsEmpty()
    {
        var regions = SpeechRegions.Build([], TimeSpan.FromSeconds(100), SpeechRegionOptions.Default);

        Assert.Empty(regions);
    }

    [Fact]
    public void Build_PaddingClampsAtZeroAndDuration()
    {
        var duration = TimeSpan.FromSeconds(10);
        var vad = new[]
        {
            new SpeechSpan(TimeSpan.FromSeconds(0.1), TimeSpan.FromSeconds(0.2)),
            new SpeechSpan(TimeSpan.FromSeconds(9.8), TimeSpan.FromSeconds(9.9)),
        };

        var regions = SpeechRegions.Build(vad, duration, SpeechRegionOptions.Default);

        Assert.Equal(2, regions.Count);
        Assert.Equal(TimeSpan.Zero, regions[0].Start);
        Assert.Equal(duration, regions[^1].End);
    }

    [Fact]
    public void Build_GapUnderOneSecondMerges_GapAtLeastOneSecondDoesNot()
    {
        var duration = TimeSpan.FromSeconds(100);
        var vad = new[]
        {
            new SpeechSpan(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)),
            new SpeechSpan(TimeSpan.FromSeconds(3.3), TimeSpan.FromSeconds(4)),
            new SpeechSpan(TimeSpan.FromSeconds(6.5), TimeSpan.FromSeconds(7)),
        };

        var regions = SpeechRegions.Build(vad, duration, SpeechRegionOptions.Default);

        // Spans 1 and 2 pad to [0.6,2.4] and [2.9,4.4]: a 0.5s gap, under the 1.0s merge threshold, so
        // they merge into one region. Span 3 pads to [6.1,7.4]: a 1.7s gap from the merged region's
        // end, at least the 1.0s threshold, so it stays separate.
        Assert.Equal(2, regions.Count);
        Assert.Equal(TimeSpan.FromSeconds(0.6), regions[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(4.4), regions[0].End);
        Assert.Equal(TimeSpan.FromSeconds(6.1), regions[1].Start);
        Assert.Equal(TimeSpan.FromSeconds(7.4), regions[1].End);
    }

    [Fact]
    public void Build_RegionShorterThanMinDuration_IsDropped()
    {
        // A short track clamps the padded region to well under the 0.5s minimum.
        var duration = TimeSpan.FromSeconds(0.3);
        var vad = new[] { new SpeechSpan(TimeSpan.FromSeconds(0.1), TimeSpan.FromSeconds(0.2)) };

        var regions = SpeechRegions.Build(vad, duration, SpeechRegionOptions.Default);

        Assert.Empty(regions);
    }

    [Fact]
    public void Build_RegionLongerThanMaxDuration_SplitsAtLargestInternalGap()
    {
        var duration = TimeSpan.FromSeconds(100);
        var vad = new[]
        {
            new SpeechSpan(TimeSpan.Zero, TimeSpan.FromSeconds(25)),
            new SpeechSpan(TimeSpan.FromSeconds(26), TimeSpan.FromSeconds(65)),
        };

        var regions = SpeechRegions.Build(vad, duration, SpeechRegionOptions.Default);

        // The two source spans merge (their padded gap is under 1.0s) into one 65.4s region, over the
        // 60s cap, so it splits at the midpoint of the one internal VAD gap (25s to 26s -> 25.5s).
        Assert.Equal(2, regions.Count);
        Assert.True(regions[0].Duration <= SpeechRegionOptions.Default.MaxRegionDuration);
        Assert.True(regions[1].Duration <= SpeechRegionOptions.Default.MaxRegionDuration);
        Assert.Equal(TimeSpan.FromSeconds(25.5), regions[0].End);
        Assert.Equal(regions[0].End, regions[1].Start);
        Assert.Equal(TimeSpan.FromSeconds(65.4), regions[1].End);
    }

    [Fact]
    public void Build_RegionLongerThanMaxDurationWithNoInternalGap_HardCutsAtMaxDuration()
    {
        var duration = TimeSpan.FromSeconds(100);
        var vad = new[] { new SpeechSpan(TimeSpan.Zero, TimeSpan.FromSeconds(70)) };

        var regions = SpeechRegions.Build(vad, duration, SpeechRegionOptions.Default);

        // A single source span leaves no internal gap to split at, so the cut lands exactly 60s in.
        Assert.Equal(2, regions.Count);
        Assert.Equal(TimeSpan.Zero, regions[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(60), regions[0].End);
        Assert.Equal(TimeSpan.FromSeconds(60), regions[1].Start);
        Assert.Equal(TimeSpan.FromSeconds(70.4), regions[1].End);
    }

    [Fact]
    public void Build_UnsortedInput_ProducesTheSameRegionsAsSorted()
    {
        var duration = TimeSpan.FromSeconds(100);
        var vad = new[]
        {
            new SpeechSpan(TimeSpan.FromSeconds(6.5), TimeSpan.FromSeconds(7)),
            new SpeechSpan(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)),
            new SpeechSpan(TimeSpan.FromSeconds(3.3), TimeSpan.FromSeconds(4)),
        };

        var regions = SpeechRegions.Build(vad, duration, SpeechRegionOptions.Default);

        Assert.Equal(2, regions.Count);
        Assert.Equal(TimeSpan.FromSeconds(0.6), regions[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(4.4), regions[0].End);
        Assert.Equal(TimeSpan.FromSeconds(6.1), regions[1].Start);
        Assert.Equal(TimeSpan.FromSeconds(7.4), regions[1].End);
    }

    [Fact]
    public void Build_InvalidSpans_AreIgnored()
    {
        var duration = TimeSpan.FromSeconds(10);
        var vad = new[]
        {
            new SpeechSpan(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)),
            new SpeechSpan(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(4)),
            new SpeechSpan(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1.2)),
        };

        var regions = SpeechRegions.Build(vad, duration, SpeechRegionOptions.Default);

        Assert.Single(regions);
    }
}
