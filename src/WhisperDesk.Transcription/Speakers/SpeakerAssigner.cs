using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// Attributes each Whisper segment in a track to a diarized speaker span. Pure and independent of
/// sherpa-onnx so it is directly unit-testable.
/// </summary>
public static class SpeakerAssigner
{
    /// <param name="segments">The Whisper segments produced for one track, in time order.</param>
    /// <param name="spans">The diarization spans for the same track's audio.</param>
    /// <param name="source">Unused by the assignment rule itself; kept for callers/logging symmetry with the rest of the pipeline.</param>
    /// <param name="clusterToSpeakerId">
    /// Maps a 0-based sherpa cluster index to a stable speaker id. Called in segment (time) order, so
    /// a closure that assigns ids on first sight naturally numbers clusters by order of first appearance.
    /// </param>
    public static void Assign(
        IList<TranscriptSegment> segments,
        IReadOnlyList<SpeakerSpan> spans,
        TranscriptSource source,
        Func<int, string> clusterToSpeakerId)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(spans);
        ArgumentNullException.ThrowIfNull(clusterToSpeakerId);
        _ = source;

        if (spans.Count == 0)
        {
            // No diarization result at all: leave SpeakerId null so EnsureConsistent later assigns
            // the source's single default speaker.
            return;
        }

        foreach (var segment in segments)
        {
            var cluster = PickCluster(segment, spans);
            segment.SpeakerId = clusterToSpeakerId(cluster);
        }
    }

    private static int PickCluster(TranscriptSegment segment, IReadOnlyList<SpeakerSpan> spans)
    {
        var bestOverlap = TimeSpan.Zero;
        int? bestCluster = null;
        foreach (var span in spans)
        {
            var overlap = Overlap(segment.Start, segment.End, span.Start, span.End);
            if (overlap > TimeSpan.Zero && overlap > bestOverlap)
            {
                bestOverlap = overlap;
                bestCluster = span.Cluster;
            }
        }

        if (bestCluster is not null)
        {
            return bestCluster.Value;
        }

        // No span overlaps this segment at all (a gap in diarization, or a segment shorter than the
        // minimum span duration): fall back to whichever span's midpoint is nearest.
        var segmentMidpoint = Midpoint(segment.Start, segment.End);
        var nearest = spans[0];
        var nearestDistance = long.MaxValue;
        foreach (var span in spans)
        {
            var distance = Math.Abs((Midpoint(span.Start, span.End) - segmentMidpoint).Ticks);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = span;
            }
        }

        return nearest.Cluster;
    }

    private static TimeSpan Overlap(TimeSpan aStart, TimeSpan aEnd, TimeSpan bStart, TimeSpan bEnd)
    {
        var start = aStart > bStart ? aStart : bStart;
        var end = aEnd < bEnd ? aEnd : bEnd;
        return end > start ? end - start : TimeSpan.Zero;
    }

    private static TimeSpan Midpoint(TimeSpan start, TimeSpan end) => start + TimeSpan.FromTicks((end - start).Ticks / 2);
}
