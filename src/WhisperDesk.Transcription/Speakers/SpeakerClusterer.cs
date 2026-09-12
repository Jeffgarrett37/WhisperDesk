namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// Pure agglomerative clustering (average linkage, cosine distance) over unit-length embedding
/// vectors, plus the span-boundary healing step that follows global re-clustering. Independent of
/// sherpa-onnx so both are directly unit-testable: inputs are tens to low hundreds of vectors, so
/// the O(n^2)-per-merge approach is more than fast enough.
/// </summary>
public static class SpeakerClusterer
{
    /// <summary>
    /// Clusters <paramref name="unitVectors"/> (each assumed already L2-normalized) and returns one
    /// cluster label per input vector, in input order.
    /// </summary>
    /// <param name="exactCount">
    /// When positive, merge down to exactly this many clusters (or fewer inputs than requested, in
    /// which case every input keeps its own cluster). When null or non-positive, cluster
    /// automatically: keep merging the closest pair while their distance is below <paramref name="threshold"/>.
    /// </param>
    /// <param name="threshold">Auto-mode merge distance threshold (1 - cosine similarity); ignored when <paramref name="exactCount"/> is set.</param>
    public static IReadOnlyList<int> Cluster(IReadOnlyList<float[]> unitVectors, int? exactCount, double threshold)
    {
        ArgumentNullException.ThrowIfNull(unitVectors);
        var n = unitVectors.Count;
        if (n == 0)
        {
            return [];
        }

        if (n == 1)
        {
            return [0];
        }

        var clusters = new List<List<int>>(n);
        for (var i = 0; i < n; i++)
        {
            clusters.Add([i]);
        }

        var targetCount = exactCount is > 0 ? Math.Min(exactCount.Value, n) : (int?)null;

        while (clusters.Count > 1)
        {
            if (targetCount is int t && clusters.Count <= t)
            {
                break;
            }

            var bestI = 0;
            var bestJ = 1;
            var bestDistance = double.MaxValue;
            for (var i = 0; i < clusters.Count; i++)
            {
                for (var j = i + 1; j < clusters.Count; j++)
                {
                    var distance = AverageLinkageDistance(clusters[i], clusters[j], unitVectors);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        bestI = i;
                        bestJ = j;
                    }
                }
            }

            if (targetCount is null && bestDistance >= threshold)
            {
                break;
            }

            clusters[bestI].AddRange(clusters[bestJ]);
            clusters.RemoveAt(bestJ);
        }

        var labels = new int[n];
        for (var clusterIndex = 0; clusterIndex < clusters.Count; clusterIndex++)
        {
            foreach (var memberIndex in clusters[clusterIndex])
            {
                labels[memberIndex] = clusterIndex;
            }
        }

        return labels;
    }

    /// <summary>
    /// Merges consecutive same-speaker spans (already sorted by start) whose gap is smaller than
    /// <paramref name="maxGap"/>, healing cuts introduced at chunk boundaries.
    /// </summary>
    public static IReadOnlyList<SpeakerSpan> MergeAdjacentSameSpeakerSpans(IReadOnlyList<SpeakerSpan> spansSortedByStart, TimeSpan maxGap)
    {
        ArgumentNullException.ThrowIfNull(spansSortedByStart);
        if (spansSortedByStart.Count == 0)
        {
            return [];
        }

        var merged = new List<SpeakerSpan>(spansSortedByStart.Count) { spansSortedByStart[0] };
        for (var i = 1; i < spansSortedByStart.Count; i++)
        {
            var span = spansSortedByStart[i];
            var last = merged[^1];
            if (last.Cluster == span.Cluster && span.Start - last.End < maxGap)
            {
                var end = span.End > last.End ? span.End : last.End;
                merged[^1] = last with { End = end };
                continue;
            }

            merged.Add(span);
        }

        return merged;
    }

    private static double AverageLinkageDistance(List<int> a, List<int> b, IReadOnlyList<float[]> vectors)
    {
        double sum = 0;
        foreach (var i in a)
        {
            foreach (var j in b)
            {
                sum += 1d - Dot(vectors[i], vectors[j]);
            }
        }

        return sum / (a.Count * b.Count);
    }

    private static double Dot(float[] a, float[] b)
    {
        double sum = 0;
        for (var i = 0; i < a.Length; i++)
        {
            sum += (double)a[i] * b[i];
        }

        return sum;
    }
}
