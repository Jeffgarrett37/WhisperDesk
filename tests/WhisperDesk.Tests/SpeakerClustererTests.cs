using WhisperDesk.Transcription.Speakers;

namespace WhisperDesk.Tests;

public sealed class SpeakerClustererTests
{
    [Fact]
    public void Cluster_ExactCount_MergesDownToRequestedK()
    {
        // Four near-identical vectors (two near (1,0), two near (0,1)) requested as exactly 2 clusters.
        float[][] vectors =
        [
            [1f, 0.01f],
            [0.99f, 0f],
            [0.01f, 1f],
            [0f, 0.99f],
        ];

        var labels = SpeakerClusterer.Cluster(Normalize(vectors), exactCount: 2, threshold: 0.5);

        Assert.Equal(2, labels.Distinct().Count());
        Assert.Equal(labels[0], labels[1]);
        Assert.Equal(labels[2], labels[3]);
        Assert.NotEqual(labels[0], labels[2]);
    }

    [Fact]
    public void Cluster_FixedOne_CollapsesClearlySeparatedGroupsIntoOneSpeaker()
    {
        // The count the user picked is authoritative: asking for one speaker must return one
        // cluster even when the embeddings would separate cleanly on their own, which is what makes
        // the "1" option in the speaker-count dropdown meaningful for a single-presenter recording.
        float[][] vectors =
        [
            [1f, 0f],
            [0.99f, 0.01f],
            [0f, 1f],
            [0.01f, 0.99f],
        ];

        var labels = SpeakerClusterer.Cluster(Normalize(vectors), exactCount: 1, threshold: 0.5);

        Assert.Single(labels.Distinct());
        Assert.Equal(4, labels.Count);
    }

    [Fact]
    public void Cluster_Auto_SeparatesTwoClearlySeparatedGroups()
    {
        float[][] vectors =
        [
            [1f, 0f],
            [0f, 1f],
        ];

        var labels = SpeakerClusterer.Cluster(Normalize(vectors), exactCount: null, threshold: 0.5);

        Assert.Equal(2, labels.Distinct().Count());
    }

    [Fact]
    public void Cluster_Auto_MergesNearIdenticalVectors()
    {
        float[][] vectors =
        [
            [1f, 0f],
            [0.999f, 0.001f],
        ];

        var labels = SpeakerClusterer.Cluster(Normalize(vectors), exactCount: null, threshold: 0.5);

        Assert.Equal(labels[0], labels[1]);
    }

    [Fact]
    public void Cluster_SingleInput_ReturnsOneCluster()
    {
        var labels = SpeakerClusterer.Cluster(Normalize([[1f, 0f]]), exactCount: null, threshold: 0.5);

        Assert.Equal([0], labels);
    }

    [Fact]
    public void Cluster_FewerInputsThanRequestedK_ReturnsInputCount()
    {
        float[][] vectors =
        [
            [1f, 0f],
            [0f, 1f],
        ];

        var labels = SpeakerClusterer.Cluster(Normalize(vectors), exactCount: 5, threshold: 0.5);

        Assert.Equal(2, labels.Distinct().Count());
    }

    [Fact]
    public void MergeAdjacentSameSpeakerSpans_SmallGap_Merges()
    {
        var spans = new[]
        {
            new SpeakerSpan(TimeSpan.FromSeconds(0), TimeSpan.FromSeconds(10), Cluster: 0),
            new SpeakerSpan(TimeSpan.FromSeconds(10.2), TimeSpan.FromSeconds(15), Cluster: 0),
        };

        var merged = SpeakerClusterer.MergeAdjacentSameSpeakerSpans(spans, TimeSpan.FromSeconds(0.5));

        var single = Assert.Single(merged);
        Assert.Equal(TimeSpan.Zero, single.Start);
        Assert.Equal(TimeSpan.FromSeconds(15), single.End);
    }

    [Fact]
    public void MergeAdjacentSameSpeakerSpans_LargeGap_DoesNotMerge()
    {
        var spans = new[]
        {
            new SpeakerSpan(TimeSpan.FromSeconds(0), TimeSpan.FromSeconds(10), Cluster: 0),
            new SpeakerSpan(TimeSpan.FromSeconds(11), TimeSpan.FromSeconds(15), Cluster: 0),
        };

        var merged = SpeakerClusterer.MergeAdjacentSameSpeakerSpans(spans, TimeSpan.FromSeconds(0.5));

        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void MergeAdjacentSameSpeakerSpans_DifferentSpeakers_DoesNotMergeRegardlessOfGap()
    {
        var spans = new[]
        {
            new SpeakerSpan(TimeSpan.FromSeconds(0), TimeSpan.FromSeconds(10), Cluster: 0),
            new SpeakerSpan(TimeSpan.FromSeconds(10.1), TimeSpan.FromSeconds(15), Cluster: 1),
        };

        var merged = SpeakerClusterer.MergeAdjacentSameSpeakerSpans(spans, TimeSpan.FromSeconds(0.5));

        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void Cluster_FixedCount_OutlierDoesNotConsumeARequestedSlot()
    {
        var (vectors, weights) = BuildTwoGroupsWithOutlier(outlierWeight: 0.3);

        var labels = SpeakerClusterer.Cluster(vectors, weights, exactCount: 2, threshold: 0.8, minClusterWeight: 3);

        Assert.Equal(2, labels.Distinct().Count());

        var aLabel = labels[0];
        for (var i = 0; i < 45; i++)
        {
            Assert.Equal(aLabel, labels[i]);
        }

        var bLabel = labels[45];
        Assert.NotEqual(aLabel, bLabel);
        for (var i = 45; i < 90; i++)
        {
            Assert.Equal(bLabel, labels[i]);
        }

        var outlierLabel = labels[90];
        Assert.True(outlierLabel == aLabel || outlierLabel == bLabel);
    }

    [Fact]
    public void Cluster_FixedCount_PlainCutWouldHaveIsolatedTheOutlier()
    {
        var (vectors, _) = BuildTwoGroupsWithOutlier(outlierWeight: 0.3);

        var labels = SpeakerClusterer.Cluster(vectors, exactCount: 2, threshold: 0.8);

        var outlierLabel = labels[90];
        for (var i = 0; i < 90; i++)
        {
            Assert.NotEqual(outlierLabel, labels[i]);
        }
    }

    [Fact]
    public void Cluster_Auto_AbsorbsTinyOutlierIntoNearestSubstantiveCluster()
    {
        var (vectors, weights) = BuildTwoGroupsWithOutlier(outlierWeight: 0.3);

        // The plain cut at this threshold separates A, B, and the outlier into 3 clusters.
        var plainLabels = SpeakerClusterer.Cluster(vectors, exactCount: null, threshold: 0.8);
        Assert.Equal(3, plainLabels.Distinct().Count());

        var weightedLabels = SpeakerClusterer.Cluster(vectors, weights, exactCount: null, threshold: 0.8, minClusterWeight: 3);

        Assert.Equal(2, weightedLabels.Distinct().Count());
    }

    [Fact]
    public void Cluster_FixedCount_AllInputsTiny_FallsBackToPlainCut()
    {
        float[][] vectors =
        [
            [1f, 0.01f],
            [0.99f, 0f],
            [0.98f, 0.02f],
            [0.01f, 1f],
            [0f, 0.99f],
            [0.02f, 0.98f],
        ];
        var normalized = Normalize(vectors);
        var weights = Enumerable.Repeat(0.1, normalized.Count).ToList();

        var plainLabels = SpeakerClusterer.Cluster(normalized, exactCount: 2, threshold: 0.5);
        var weightedLabels = SpeakerClusterer.Cluster(normalized, weights, exactCount: 2, threshold: 0.5, minClusterWeight: 3);

        Assert.Equal(2, weightedLabels.Distinct().Count());
        Assert.Equal(plainLabels, weightedLabels);
    }

    [Fact]
    public void Cluster_WeightedOverload_UnitWeightsZeroMinimum_MatchesPlainOverload()
    {
        var vectors = BuildDeterministicVectors(12);
        var weights = Enumerable.Repeat(1d, vectors.Count).ToList();

        var plainFixed = SpeakerClusterer.Cluster(vectors, exactCount: 3, threshold: 0.5);
        var weightedFixed = SpeakerClusterer.Cluster(vectors, weights, exactCount: 3, threshold: 0.5, minClusterWeight: 0);
        Assert.Equal(plainFixed, weightedFixed);

        var plainAuto = SpeakerClusterer.Cluster(vectors, exactCount: null, threshold: 0.5);
        var weightedAuto = SpeakerClusterer.Cluster(vectors, weights, exactCount: null, threshold: 0.5, minClusterWeight: 0);
        Assert.Equal(plainAuto, weightedAuto);
    }

    [Fact]
    public void Cluster_WeightedOverload_WeightCountMismatch_Throws()
    {
        var vectors = Normalize([[1f, 0f], [0f, 1f]]);
        var weights = new List<double> { 1d };

        Assert.Throws<ArgumentException>(() =>
            SpeakerClusterer.Cluster(vectors, weights, exactCount: 2, threshold: 0.5, minClusterWeight: 0));
    }

    /// <summary>
    /// 45 vectors near direction A, 45 near direction B, plus one far-away outlier (orthogonal to
    /// both) with a small weight. Weights for the A/B groups are 10 each; the outlier's weight is
    /// <paramref name="outlierWeight"/>.
    /// </summary>
    private static (List<float[]> Vectors, List<double> Weights) BuildTwoGroupsWithOutlier(double outlierWeight)
    {
        var vectors = new List<float[]>();
        var weights = new List<double>();

        for (var i = 0; i < 45; i++)
        {
            var jitter = (float)((i % 7) - 3) * 0.001f;
            vectors.Add(NormalizeOne([1f + jitter, 0.001f * i, 0f]));
            weights.Add(10);
        }

        for (var i = 0; i < 45; i++)
        {
            var jitter = (float)((i % 5) - 2) * 0.001f;
            vectors.Add(NormalizeOne([0.001f * i, 1f + jitter, 0f]));
            weights.Add(10);
        }

        vectors.Add(NormalizeOne([0f, 0f, 1f]));
        weights.Add(outlierWeight);

        return (vectors, weights);
    }

    private static List<float[]> BuildDeterministicVectors(int count)
    {
        var vectors = new List<float[]>();
        for (var i = 0; i < count; i++)
        {
            var angle = i * 0.37 + (i % 3) * 1.9;
            vectors.Add(NormalizeOne([(float)Math.Sin(angle), (float)Math.Cos(angle), (float)Math.Sin(angle * 0.5)]));
        }

        return vectors;
    }

    private static float[] NormalizeOne(float[] vector)
    {
        var norm = Math.Sqrt(vector.Sum(v => (double)v * v));
        return vector.Select(v => (float)(v / norm)).ToArray();
    }

    private static List<float[]> Normalize(float[][] vectors) => vectors.Select(NormalizeOne).ToList();
}
