using WhisperDesk.Audio.Capture;

namespace WhisperDesk.App.ViewModels;

/// <summary>One bar of the recording view's level graph: its height as a fraction (0..1) and whether it is one of the newest.</summary>
public sealed record LevelBar(double Fraction, bool IsRecent);

/// <summary>
/// The last <see cref="Capacity"/> level samples of one source, oldest first. The recording view draws
/// one bar per sample, so a new sample pushes the oldest off the left. Missing history (the first
/// seconds of a recording) reads as silent bars, so the graph always has a fixed width.
/// </summary>
public sealed class LevelHistoryBuffer
{
    /// <summary>The number of bars in the mock's graph.</summary>
    public const int DefaultCapacity = 20;

    /// <summary>How many of the newest bars take the lighter "recent" colour.</summary>
    public const int RecentCount = 3;

    private readonly float[] samples;
    private int next;
    private int count;

    public LevelHistoryBuffer(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        samples = new float[capacity];
    }

    public int Capacity => samples.Length;

    /// <summary>How many real samples have been added, up to <see cref="Capacity"/>.</summary>
    public int Count => count;

    /// <summary>Adds a linear peak (0..1), dropping the oldest sample when full.</summary>
    public void Add(float peak)
    {
        samples[next] = Math.Clamp(float.IsNaN(peak) ? 0f : peak, 0f, 1f);
        next = (next + 1) % samples.Length;
        if (count < samples.Length)
        {
            count++;
        }
    }

    public void Clear()
    {
        Array.Clear(samples);
        next = 0;
        count = 0;
    }

    /// <summary>The samples oldest to newest, always <see cref="Capacity"/> long, padded with silence at the old end.</summary>
    public float[] Snapshot()
    {
        var result = new float[samples.Length];
        var start = (next - count + samples.Length) % samples.Length;
        var offset = samples.Length - count;
        for (var index = 0; index < count; index++)
        {
            result[offset + index] = samples[(start + index) % samples.Length];
        }

        return result;
    }

    /// <summary>
    /// The bars to draw: dB-scaled heights (never below <paramref name="minimumFraction"/>, so silence is
    /// still a visible stub) with the newest <see cref="RecentCount"/> flagged as recent.
    /// </summary>
    public IReadOnlyList<LevelBar> ToBars(double minimumFraction = 0.04)
    {
        var snapshot = Snapshot();
        var bars = new LevelBar[snapshot.Length];
        for (var index = 0; index < snapshot.Length; index++)
        {
            bars[index] = new LevelBar(
                Math.Max(minimumFraction, AudioLevel.ToFraction(snapshot[index])),
                index >= snapshot.Length - RecentCount);
        }

        return bars;
    }
}

/// <summary>
/// Turns the view model's ~25 FPS poll into one history sample every <see cref="Interval"/> (about
/// 120 ms): it keeps the loudest peak seen since the last sample, so a short transient between samples
/// is not lost. Time is passed in, so tests need no clock.
/// </summary>
public sealed class LevelSampler
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(120);

    private float held;
    private long lastSampleMs = long.MinValue;

    /// <summary>Offers the latest peak at <paramref name="nowMs"/>; returns true and the sample when one is due.</summary>
    public bool TryTake(long nowMs, float peak, out float sample)
    {
        held = Math.Max(held, float.IsNaN(peak) ? 0f : peak);
        if (lastSampleMs != long.MinValue && nowMs - lastSampleMs < (long)Interval.TotalMilliseconds)
        {
            sample = 0f;
            return false;
        }

        sample = held;
        held = 0f;
        lastSampleMs = nowMs;
        return true;
    }

    public void Reset()
    {
        held = 0f;
        lastSampleMs = long.MinValue;
    }
}
