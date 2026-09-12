namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// Splits a sample count into contiguous, non-overlapping chunk boundaries for chunk-parallel
/// diarization. Pure and independent of sherpa-onnx so it is directly unit-testable.
/// </summary>
public static class AudioChunker
{
    public const int ChunkSeconds = 180;

    public const int MinRemainderSeconds = 60;

    /// <summary>One contiguous slice of the input, expressed as sample offsets (end-exclusive).</summary>
    public readonly record struct Chunk(int StartSample, int EndSample)
    {
        public int Length => EndSample - StartSample;
    }

    /// <summary>
    /// Builds chunk boundaries of <see cref="ChunkSeconds"/> each. If the final remainder would be
    /// shorter than <see cref="MinRemainderSeconds"/>, it is appended to the previous chunk instead
    /// of forming its own short chunk. Boundaries are contiguous and cover every sample exactly once.
    /// </summary>
    public static IReadOnlyList<Chunk> Build(int totalSamples, int sampleRate)
    {
        if (totalSamples <= 0 || sampleRate <= 0)
        {
            return [];
        }

        var chunkSamples = ChunkSeconds * sampleRate;
        var minRemainderSamples = MinRemainderSeconds * sampleRate;
        var chunks = new List<Chunk>();
        var start = 0;
        while (start < totalSamples)
        {
            var remaining = totalSamples - start;
            var length = Math.Min(chunkSamples, remaining);
            var trailingRemainder = remaining - length;
            if (trailingRemainder > 0 && trailingRemainder < minRemainderSamples)
            {
                // What would be left after this chunk is too short to stand on its own: absorb it
                // into this (now final) chunk instead.
                length = remaining;
            }

            chunks.Add(new Chunk(start, start + length));
            start += length;
        }

        return chunks;
    }
}
