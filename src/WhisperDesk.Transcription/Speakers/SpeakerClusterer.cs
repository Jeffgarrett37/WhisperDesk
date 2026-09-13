namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// Pure agglomerative clustering (average linkage, cosine distance) over unit-length embedding
/// vectors, plus the span-boundary healing step that follows global re-clustering. Independent of
/// sherpa-onnx so both are directly unit-testable: inputs are tens to low hundreds of vectors, so
/// the O(n^2)-per-merge approach is more than fast enough.
/// </summary>
/// <remarks>
/// The weighted overload additionally tracks how much speech (in seconds) backs each embedding, so
/// a single short, non-representative embedding (background noise, a laugh, a sliver of crosstalk)
/// cannot occupy a whole requested speaker slot on its own. A cluster is "substantive" once its
/// summed weight reaches a caller-supplied minimum; clusters that never reach it are absorbed into
/// their nearest substantive neighbor after the merge sequence would otherwise have stopped. With
/// every weight equal to 1 and a zero minimum this reduces exactly to the unweighted algorithm.
/// </remarks>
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
    public static IReadOnlyList<int> Cluster(IReadOnlyList<float[]> unitVectors, int? exactCount, double threshold) =>
        Cluster(unitVectors, unitVectors.Select(_ => 1d).ToList(), exactCount, threshold, minClusterWeight: 0d);

    /// <summary>
    /// As <see cref="Cluster(IReadOnlyList{float[]},int?,double)"/>, but each input vector carries a
    /// <paramref name="weights"/> entry (seconds of speech behind that embedding) and a cluster must
    /// accumulate at least <paramref name="minClusterWeight"/> total weight to count as substantive.
    /// See the type-level remarks for the absorption behavior this enables.
    /// </summary>
    public static IReadOnlyList<int> Cluster(
        IReadOnlyList<float[]> unitVectors,
        IReadOnlyList<double> weights,
        int? exactCount,
        double threshold,
        double minClusterWeight)
    {
        ArgumentNullException.ThrowIfNull(unitVectors);
        ArgumentNullException.ThrowIfNull(weights);
        if (weights.Count != unitVectors.Count)
        {
            throw new ArgumentException(
                $"{nameof(weights)}.Count ({weights.Count}) must match {nameof(unitVectors)}.Count ({unitVectors.Count}).",
                nameof(weights));
        }

        var n = unitVectors.Count;
        if (n == 0)
        {
            return [];
        }

        if (n == 1)
        {
            return [0];
        }

        var steps = BuildMergeSequence(unitVectors);
        var targetCount = exactCount is > 0 ? Math.Min(exactCount.Value, n) : (int?)null;

        List<List<int>> clusters;
        if (targetCount is int k)
        {
            clusters = CutForFixedCount(steps, n, k, unitVectors, weights, minClusterWeight);
        }
        else
        {
            clusters = CutAtThreshold(steps, n, threshold);
            clusters = AbsorbNonSubstantive(clusters, unitVectors, weights, minClusterWeight);
        }

        return Relabel(clusters, n);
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

    /// <summary>
    /// One row of the average-linkage merge sequence: at this step, the cluster sets named by
    /// <see cref="IndexI"/> and <see cref="IndexJ"/> (indices into the running cluster list just
    /// before this merge) combined at <see cref="Distance"/>. Replaying rows 0..t-1 against the
    /// initial n singleton clusters reproduces the clustering state with n-t clusters remaining.
    /// </summary>
    private readonly record struct MergeStep(int IndexI, int IndexJ, double Distance);

    private static List<MergeStep> BuildMergeSequence(IReadOnlyList<float[]> vectors)
    {
        var n = vectors.Count;
        var clusters = new List<List<int>>(n);
        for (var i = 0; i < n; i++)
        {
            clusters.Add([i]);
        }

        var steps = new List<MergeStep>(n - 1);
        while (clusters.Count > 1)
        {
            var (bestI, bestJ, bestDistance) = FindClosestPair(clusters, vectors);
            steps.Add(new MergeStep(bestI, bestJ, bestDistance));
            clusters[bestI].AddRange(clusters[bestJ]);
            clusters.RemoveAt(bestJ);
        }

        return steps;
    }

    private static (int BestI, int BestJ, double BestDistance) FindClosestPair(List<List<int>> clusters, IReadOnlyList<float[]> vectors)
    {
        var bestI = 0;
        var bestJ = 1;
        var bestDistance = double.MaxValue;
        for (var i = 0; i < clusters.Count; i++)
        {
            for (var j = i + 1; j < clusters.Count; j++)
            {
                var distance = AverageLinkageDistance(clusters[i], clusters[j], vectors);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestI = i;
                    bestJ = j;
                }
            }
        }

        return (bestI, bestJ, bestDistance);
    }

    /// <summary>Replays merge steps to produce the clustering state with exactly <paramref name="clusterCount"/> clusters remaining.</summary>
    private static List<List<int>> ReplayToClusterCount(List<MergeStep> steps, int n, int clusterCount)
    {
        var clusters = new List<List<int>>(n);
        for (var i = 0; i < n; i++)
        {
            clusters.Add([i]);
        }

        var mergesToApply = n - clusterCount;
        for (var t = 0; t < mergesToApply; t++)
        {
            var step = steps[t];
            clusters[step.IndexI].AddRange(clusters[step.IndexJ]);
            clusters.RemoveAt(step.IndexJ);
        }

        return clusters;
    }

    private static List<List<int>> CutAtThreshold(List<MergeStep> steps, int n, double threshold)
    {
        var stopAt = steps.Count;
        for (var t = 0; t < steps.Count; t++)
        {
            if (steps[t].Distance >= threshold)
            {
                stopAt = t;
                break;
            }
        }

        return ReplayToClusterCount(steps, n, n - stopAt);
    }

    private static double ClusterWeight(List<int> cluster, IReadOnlyList<double> weights)
    {
        double sum = 0;
        foreach (var index in cluster)
        {
            sum += weights[index];
        }

        return sum;
    }

    private static List<List<int>> CutForFixedCount(
        List<MergeStep> steps,
        int n,
        int k,
        IReadOnlyList<float[]> vectors,
        IReadOnlyList<double> weights,
        double minClusterWeight)
    {
        // Walk from the coarsest cut (k clusters) toward the finest (n clusters), taking the first
        // cut that already has at least k substantive clusters.
        for (var clusterCount = k; clusterCount <= n; clusterCount++)
        {
            var clusters = ReplayToClusterCount(steps, n, clusterCount);
            var substantiveCount = clusters.Count(c => ClusterWeight(c, weights) >= minClusterWeight);
            if (substantiveCount >= k)
            {
                var absorbed = AbsorbNonSubstantive(clusters, vectors, weights, minClusterWeight);
                return ReduceToExactSubstantiveCount(absorbed, k, vectors);
            }
        }

        // No cut ever reaches k substantive clusters (e.g. very short/uniform audio) - fall back to
        // today's plain k-cut with no absorption.
        return ReplayToClusterCount(steps, n, k);
    }

    /// <summary>
    /// Merges every non-substantive cluster into its nearest substantive cluster (by average-linkage
    /// distance between the two member sets). Returns the input unchanged if there is no substantive
    /// cluster to absorb into, or nothing to absorb.
    /// </summary>
    private static List<List<int>> AbsorbNonSubstantive(
        List<List<int>> clusters,
        IReadOnlyList<float[]> vectors,
        IReadOnlyList<double> weights,
        double minClusterWeight)
    {
        var substantive = new List<List<int>>();
        var nonSubstantive = new List<List<int>>();
        foreach (var cluster in clusters)
        {
            if (ClusterWeight(cluster, weights) >= minClusterWeight)
            {
                substantive.Add(cluster);
            }
            else
            {
                nonSubstantive.Add(cluster);
            }
        }

        if (substantive.Count == 0 || nonSubstantive.Count == 0)
        {
            return clusters;
        }

        foreach (var orphan in nonSubstantive)
        {
            var closestIndex = 0;
            var closestDistance = double.MaxValue;
            for (var i = 0; i < substantive.Count; i++)
            {
                var distance = AverageLinkageDistance(substantive[i], orphan, vectors);
                if (distance < closestDistance)
                {
                    closestDistance = distance;
                    closestIndex = i;
                }
            }

            substantive[closestIndex].AddRange(orphan);
        }

        return substantive;
    }

    /// <summary>
    /// If absorption still leaves more than <paramref name="k"/> clusters, repeatedly merges the
    /// closest pair until exactly k remain.
    /// </summary>
    private static List<List<int>> ReduceToExactSubstantiveCount(
        List<List<int>> clusters,
        int k,
        IReadOnlyList<float[]> vectors)
    {
        while (clusters.Count > k)
        {
            var (bestI, bestJ, _) = FindClosestPair(clusters, vectors);
            clusters[bestI].AddRange(clusters[bestJ]);
            clusters.RemoveAt(bestJ);
        }

        return clusters;
    }

    private static int[] Relabel(List<List<int>> clusters, int n)
    {
        var labels = new int[n];
        for (var clusterIndex = 0; clusterIndex < clusters.Count; clusterIndex++)
        {
            foreach (var memberIndex in clusters[clusterIndex])
            {
                labels[memberIndex] = clusterIndex;
            }
        }

        // Relabel compactly by first appearance in input order (clusters are already produced in a
        // stable but not necessarily first-appearance-sorted order after absorption/reduction).
        var mapping = new Dictionary<int, int>();
        var result = new int[n];
        for (var i = 0; i < n; i++)
        {
            var original = labels[i];
            if (!mapping.TryGetValue(original, out var compact))
            {
                compact = mapping.Count;
                mapping[original] = compact;
            }

            result[i] = compact;
        }

        return result;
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
