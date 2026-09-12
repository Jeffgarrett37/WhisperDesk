using WhisperDesk.Transcription.Speakers;

namespace WhisperDesk.Tests;

public sealed class AudioChunkerTests
{
    private const int SampleRate = 16_000;

    [Fact]
    public void Build_ShortAudio_ProducesOneChunk()
    {
        var chunks = AudioChunker.Build(30 * SampleRate, SampleRate);

        var chunk = Assert.Single(chunks);
        Assert.Equal(0, chunk.StartSample);
        Assert.Equal(30 * SampleRate, chunk.EndSample);
    }

    [Fact]
    public void Build_200Seconds_AbsorbsShortRemainderIntoOneChunk()
    {
        // 180s chunk would leave a 20s remainder, which is < the 60s minimum, so it is absorbed:
        // the whole 200s of audio becomes a single chunk.
        var totalSamples = 200 * SampleRate;

        var chunks = AudioChunker.Build(totalSamples, SampleRate);

        var chunk = Assert.Single(chunks);
        Assert.Equal(0, chunk.StartSample);
        Assert.Equal(totalSamples, chunk.EndSample);
    }

    [Fact]
    public void Build_400Seconds_SecondChunkAbsorbsTheShortFinalRemainder()
    {
        // 180 + 180 + 40 naively; the trailing 40s remainder is < 60s, so it is appended to the
        // previous (second) chunk instead of forming its own: 180s then 220s.
        var totalSamples = 400 * SampleRate;

        var chunks = AudioChunker.Build(totalSamples, SampleRate);

        Assert.Equal(2, chunks.Count);
        Assert.Equal((0, 180 * SampleRate), (chunks[0].StartSample, chunks[0].EndSample));
        Assert.Equal((180 * SampleRate, totalSamples), (chunks[1].StartSample, chunks[1].EndSample));
    }

    [Fact]
    public void Build_BoundariesAreContiguousAndCoverEverySampleExactlyOnce()
    {
        var totalSamples = (7 * AudioChunker.ChunkSeconds + 37) * SampleRate;

        var chunks = AudioChunker.Build(totalSamples, SampleRate);

        Assert.NotEmpty(chunks);
        Assert.Equal(0, chunks[0].StartSample);
        for (var i = 1; i < chunks.Count; i++)
        {
            Assert.Equal(chunks[i - 1].EndSample, chunks[i].StartSample);
        }

        Assert.Equal(totalSamples, chunks[^1].EndSample);
    }

    [Fact]
    public void Build_NoSamples_ReturnsNoChunks()
    {
        Assert.Empty(AudioChunker.Build(0, SampleRate));
    }
}
