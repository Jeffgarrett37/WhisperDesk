namespace WhisperDesk.Transcription.Speech;

/// <summary>
/// Turns raw VAD spans into the regions actually fed to Whisper: padded, merged, filtered, and
/// capped in length so progress stays granular and a runaway hallucination cannot span a whole
/// track. Pure and static; unit-tested directly.
/// </summary>
public static class SpeechRegions
{
    public static IReadOnlyList<SpeechSpan> Build(
        IReadOnlyList<SpeechSpan> vadSpans,
        TimeSpan trackDuration,
        SpeechRegionOptions options)
    {
        ArgumentNullException.ThrowIfNull(vadSpans);
        ArgumentNullException.ThrowIfNull(options);

        var valid = vadSpans
            .OrderBy(span => span.Start)
            .Select(span => Clamp(span, trackDuration))
            .Where(span => span.End > span.Start)
            .ToList();

        if (valid.Count == 0)
        {
            return [];
        }

        var merged = new List<MergedRegion>();
        foreach (var span in valid)
        {
            var padded = Clamp(new SpeechSpan(span.Start - options.Padding, span.End + options.Padding), trackDuration);
            var last = merged.Count > 0 ? merged[^1] : null;
            if (last is not null && padded.Start - last.Region.End < options.MergeGap)
            {
                var newEnd = padded.End > last.Region.End ? padded.End : last.Region.End;
                last.Region = new SpeechSpan(last.Region.Start, newEnd);
                last.Sources.Add(span);
            }
            else
            {
                merged.Add(new MergedRegion(padded, [span]));
            }
        }

        var result = new List<SpeechSpan>();
        foreach (var region in merged)
        {
            if (region.Region.Duration < options.MinRegionDuration)
            {
                continue;
            }

            SplitInto(result, region.Region, region.Sources, options.MaxRegionDuration);
        }

        return result;
    }

    /// <summary>
    /// Adds <paramref name="region"/> to <paramref name="result"/> as-is if it already fits within
    /// <paramref name="maxDuration"/>; otherwise splits it once at its largest internal VAD gap
    /// (falling back to a hard cut at <paramref name="maxDuration"/> when the contributing spans
    /// leave no internal gap) and recurses on each half.
    /// </summary>
    private static void SplitInto(
        List<SpeechSpan> result,
        SpeechSpan region,
        List<SpeechSpan> sources,
        TimeSpan maxDuration)
    {
        if (region.Duration <= maxDuration)
        {
            result.Add(region);
            return;
        }

        var splitPoint = FindSplitPoint(region, sources, maxDuration);
        var first = new SpeechSpan(region.Start, splitPoint);
        var second = new SpeechSpan(splitPoint, region.End);

        SplitInto(result, first, sources.Where(s => s.Start < splitPoint).ToList(), maxDuration);
        SplitInto(result, second, sources.Where(s => s.End > splitPoint).ToList(), maxDuration);
    }

    private static TimeSpan FindSplitPoint(SpeechSpan region, List<SpeechSpan> sources, TimeSpan maxDuration)
    {
        sources.Sort((a, b) => a.Start.CompareTo(b.Start));

        var bestGapSize = TimeSpan.Zero;
        var bestGapMidpoint = TimeSpan.Zero;
        for (var i = 1; i < sources.Count; i++)
        {
            var gapStart = sources[i - 1].End;
            var gapEnd = sources[i].Start;
            var gapSize = gapEnd - gapStart;
            if (gapSize > bestGapSize)
            {
                bestGapSize = gapSize;
                bestGapMidpoint = gapStart + TimeSpan.FromTicks(gapSize.Ticks / 2);
            }
        }

        return bestGapSize > TimeSpan.Zero ? bestGapMidpoint : region.Start + maxDuration;
    }

    private static SpeechSpan Clamp(SpeechSpan span, TimeSpan trackDuration)
    {
        var start = ClampTimeSpan(span.Start, TimeSpan.Zero, trackDuration);
        var end = ClampTimeSpan(span.End, TimeSpan.Zero, trackDuration);
        return new SpeechSpan(start, end);
    }

    private static TimeSpan ClampTimeSpan(TimeSpan value, TimeSpan min, TimeSpan max) =>
        value < min ? min : value > max ? max : value;

    private sealed class MergedRegion(SpeechSpan region, List<SpeechSpan> sources)
    {
        public SpeechSpan Region { get; set; } = region;

        public List<SpeechSpan> Sources { get; } = sources;
    }
}
