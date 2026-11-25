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
            if (last is not null && ShouldMerge(last.Region, padded, options))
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
    /// Decides whether <paramref name="next"/> joins the region being accumulated rather than
    /// starting a new one.
    /// </summary>
    /// <remarks>
    /// whisper.cpp pads every inference call out to a full 30-second mel window, so a 4-second
    /// region costs about what a 28-second one does. Gating on speech alone therefore made a
    /// conversational microphone track — many short utterances separated by multi-second gaps — pay
    /// one whole window per utterance: a measured 85 regions holding 5.5 minutes of speech took 14
    /// minutes of wall time, slower than transcribing the untrimmed track would have been.
    /// <para>
    /// So two spans also merge across a gap wider than <see cref="SpeechRegionOptions.MergeGap"/>,
    /// up to <see cref="SpeechRegionOptions.MaxBridgedSilence"/>, as long as the result still fits
    /// in one window (<see cref="SpeechRegionOptions.TargetRegionDuration"/>). Bridging is capped
    /// rather than unlimited because every bridged second is silence handed back to Whisper, which
    /// is what the gating exists to avoid; the <see cref="TranscriptCleaner"/> silence-phrase
    /// blocklist still runs against the raw VAD spans, so filler hallucinated inside bridged
    /// silence is dropped afterwards.
    /// </para>
    /// </remarks>
    private static bool ShouldMerge(SpeechSpan region, SpeechSpan next, SpeechRegionOptions options)
    {
        var gap = next.Start - region.End;
        if (gap < options.MergeGap)
        {
            // Unconditional: spans this close are one utterance, and merging them can still exceed
            // the target window (SplitInto below re-cuts anything over MaxRegionDuration).
            return true;
        }

        if (gap > options.MaxBridgedSilence)
        {
            return false;
        }

        var mergedEnd = next.End > region.End ? next.End : region.End;
        return mergedEnd - region.Start <= options.TargetRegionDuration;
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
