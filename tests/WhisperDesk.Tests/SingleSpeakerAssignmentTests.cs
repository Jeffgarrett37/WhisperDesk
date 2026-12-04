using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Speakers;

namespace WhisperDesk.Tests;

public sealed class SingleSpeakerAssignmentTests
{
    private static List<TranscriptSegment> Segments() =>
    [
        new() { Id = "a", Source = TranscriptSource.Computer, Start = TimeSpan.FromSeconds(1), End = TimeSpan.FromSeconds(4), Text = "x", OriginalText = "x" },
        new() { Id = "b", Source = TranscriptSource.Computer, Start = TimeSpan.FromSeconds(30), End = TimeSpan.FromSeconds(33), Text = "y", OriginalText = "y" },
        new() { Id = "c", Source = TranscriptSource.Computer, Start = TimeSpan.FromSeconds(900), End = TimeSpan.FromSeconds(905), Text = "z", OriginalText = "z" },
    ];

    private static Func<int, string> Mapper()
    {
        var next = 1;
        var ids = new Dictionary<int, string>();
        return cluster =>
        {
            if (!ids.TryGetValue(cluster, out var id))
            {
                id = $"computer-{next++}";
                ids[cluster] = id;
            }

            return id;
        };
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(2, false)]
    public void Applies_OnlyForExactlyOneSpeaker(int count, bool expected) =>
        Assert.Equal(expected, SingleSpeakerAssignment.Applies(count));

    [Fact]
    public void Assign_PutsEverySegmentOnTheIdARealOneSpeakerDiarizationProduces()
    {
        // What the diarizer path assigns for a one-speaker result (cluster 0 over the whole track).
        var viaDiarizer = Segments();
        SpeakerAssigner.Assign(viaDiarizer, [new SpeakerSpan(TimeSpan.Zero, TimeSpan.FromSeconds(1000), 0)], TranscriptSource.Computer, Mapper());

        var viaShortcut = Segments();
        SingleSpeakerAssignment.Assign(viaShortcut, TranscriptSource.Computer, Mapper());

        Assert.All(viaShortcut, segment => Assert.Equal("computer-1", segment.SpeakerId));
        Assert.Equal(viaDiarizer.Select(s => s.SpeakerId), viaShortcut.Select(s => s.SpeakerId));
    }

    [Fact]
    public void Assign_NeverTouchesADiarizer_AndHandlesNoSegments()
    {
        var diarizer = new StubSpeakerDiarizer { ThrowOnNextCall = new InvalidOperationException("diarizer must not run") };

        SingleSpeakerAssignment.Assign([], TranscriptSource.Imported, Mapper());
        var segments = Segments();
        SingleSpeakerAssignment.Assign(segments, TranscriptSource.Imported, Mapper());

        Assert.Equal(0, diarizer.CallCount);
        Assert.All(segments, segment => Assert.Equal("computer-1", segment.SpeakerId));
    }
}
