using NAudio.Wave;

namespace WhisperDesk.Audio.Waveform;

/// <inheritdoc />
public sealed class WaveformService : IWaveformService
{
    // Frames read per block: bounded memory whatever the file length (8192 stereo float frames = 64 KiB).
    private const int BlockFrames = 8192;

    // A handful of recordings is plenty: each entry is only bucketCount floats.
    private const int MaxCachedEntries = 16;

    private readonly object cacheLock = new();
    private readonly Dictionary<(string Id, int Buckets), IReadOnlyList<float>> cache = [];
    private readonly Queue<(string Id, int Buckets)> cacheOrder = new();

    public async Task<IReadOnlyList<float>> GetPeaksAsync(
        string recordingId,
        string filePath,
        int bucketCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recordingId);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentOutOfRangeException.ThrowIfLessThan(bucketCount, 1);

        var key = (recordingId, bucketCount);
        lock (cacheLock)
        {
            if (cache.TryGetValue(key, out var cached))
            {
                return cached;
            }
        }

        var peaks = await Task.Run(() => ComputePeaks(filePath, bucketCount, cancellationToken), cancellationToken)
            .ConfigureAwait(false);

        lock (cacheLock)
        {
            if (cache.TryAdd(key, peaks))
            {
                cacheOrder.Enqueue(key);
                while (cacheOrder.Count > MaxCachedEntries)
                {
                    cache.Remove(cacheOrder.Dequeue());
                }
            }
        }

        return peaks;
    }

    public void Forget(string recordingId)
    {
        lock (cacheLock)
        {
            foreach (var key in cache.Keys.Where(key => string.Equals(key.Id, recordingId, StringComparison.Ordinal)).ToArray())
            {
                cache.Remove(key);
            }
        }
    }

    /// <summary>
    /// One streaming pass over the file: the frames are split evenly across the buckets and each bucket
    /// keeps the largest absolute sample it sees. Public for tests.
    /// </summary>
    public static float[] ComputePeaks(string filePath, int bucketCount, CancellationToken cancellationToken)
    {
        using var reader = new AudioFileReader(filePath);
        var channels = Math.Max(1, reader.WaveFormat.Channels);
        var totalFrames = reader.Length / (sizeof(float) * channels);
        var peaks = new float[bucketCount];
        if (totalFrames <= 0)
        {
            return peaks;
        }

        var buffer = new float[BlockFrames * channels];
        long frame = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = reader.Read(buffer.AsSpan());
            if (read <= 0)
            {
                break;
            }

            var framesRead = read / channels;
            for (var i = 0; i < framesRead; i++, frame++)
            {
                var bucket = (int)Math.Min(bucketCount - 1, frame * bucketCount / totalFrames);
                var peak = peaks[bucket];
                var offset = i * channels;
                for (var channel = 0; channel < channels; channel++)
                {
                    var value = Math.Abs(buffer[offset + channel]);
                    if (value > peak)
                    {
                        peak = value;
                    }
                }

                peaks[bucket] = peak;
            }
        }

        for (var i = 0; i < peaks.Length; i++)
        {
            peaks[i] = Math.Clamp(peaks[i], 0f, 1f);
        }

        return peaks;
    }
}
