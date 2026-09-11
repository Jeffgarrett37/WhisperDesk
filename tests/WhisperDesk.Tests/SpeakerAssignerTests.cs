using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Speakers;

namespace WhisperDesk.Tests;

public sealed class SpeakerAssignerTests
{
    [Fact]
    public void Assign_PicksSpanWithLargestTemporalOverlap()
    {
        var segments = new List<TranscriptSegment>
        {
            Segment("a", 0, 4),
        };
        var spans = new[]
        {
            new SpeakerSpan(TimeSpan.FromSeconds(0), TimeSpan.FromSeconds(1), Cluster: 0),
            new SpeakerSpan(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4), Cluster: 1),
        };

        SpeakerAssigner.Assign(segments, spans, TranscriptSource.Computer, CountingMapper(out _));

        // Cluster 1 ([1,4]) overlaps the [0,4] segment for 3s vs. cluster 0's 1s, so it wins.
        Assert.Equal("computer-2", segments[0].SpeakerId);
    }

    [Fact]
    public void Assign_NoOverlap_FallsBackToNearestMidpoint()
    {
        var segments = new List<TranscriptSegment>
        {
            Segment("a", 10, 11), // midpoint 10.5s
        };
        var spans = new[]
        {
            new SpeakerSpan(TimeSpan.FromSeconds(0), TimeSpan.FromSeconds(2), Cluster: 0), // midpoint 1s, distance 9.5s
            new SpeakerSpan(TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(9.4), Cluster: 1), // midpoint 9.2s, distance 1.3s
        };

        SpeakerAssigner.Assign(segments, spans, TranscriptSource.Computer, CountingMapper(out var calls));

        Assert.Equal([1], calls);
    }

    [Fact]
    public void Assign_NoSpansAtAll_LeavesSpeakerIdNull()
    {
        var segments = new List<TranscriptSegment> { Segment("a", 0, 1) };

        SpeakerAssigner.Assign(segments, [], TranscriptSource.Computer, CountingMapper(out _));

        Assert.Null(segments[0].SpeakerId);
    }

    [Fact]
    public void Assign_NumbersClustersByOrderOfFirstAppearanceInSegments()
    {
        var segments = new List<TranscriptSegment>
        {
            Segment("a", 0, 1),
            Segment("b", 1, 2),
            Segment("c", 2, 3),
        };
        // Cluster 5 overlaps the first segment; cluster 2 overlaps the second and third.
        var spans = new[]
        {
            new SpeakerSpan(TimeSpan.FromSeconds(0), TimeSpan.FromSeconds(1), Cluster: 5),
            new SpeakerSpan(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), Cluster: 2),
        };

        var mapping = new Dictionary<int, string>();
        var next = 1;
        SpeakerAssigner.Assign(segments, spans, TranscriptSource.Imported, cluster =>
        {
            if (!mapping.TryGetValue(cluster, out var id))
            {
                id = $"imported-{next++}";
                mapping[cluster] = id;
            }

            return id;
        });

        Assert.Equal("imported-1", segments[0].SpeakerId); // cluster 5, first seen
        Assert.Equal("imported-2", segments[1].SpeakerId); // cluster 2, first seen here
        Assert.Equal("imported-2", segments[2].SpeakerId); // cluster 2 again
    }

    private static Func<int, string> CountingMapper(out List<int> callsInOrder)
    {
        var calls = new List<int>();
        callsInOrder = calls;
        return cluster =>
        {
            calls.Add(cluster);
            return $"computer-{cluster + 1}";
        };
    }

    private static TranscriptSegment Segment(string id, double startSeconds, double endSeconds) => new()
    {
        Id = id,
        Source = TranscriptSource.Computer,
        Start = TimeSpan.FromSeconds(startSeconds),
        End = TimeSpan.FromSeconds(endSeconds),
        OriginalText = "text",
        Text = "text",
    };
}
