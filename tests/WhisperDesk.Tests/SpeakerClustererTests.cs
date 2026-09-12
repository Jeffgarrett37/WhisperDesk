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

    private static List<float[]> Normalize(float[][] vectors) => vectors.Select(vector =>
    {
        var norm = Math.Sqrt(vector.Sum(v => (double)v * v));
        return vector.Select(v => (float)(v / norm)).ToArray();
    }).ToList();
}
