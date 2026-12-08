namespace WhisperDesk.Audio.Monitoring;

/// <summary>
/// A peak that rises instantly and falls away exponentially (halving every <c>halfLife</c>), so a meter
/// that is polled about 25 times a second reads smoothly. Written from the capture thread and read from
/// the UI thread, so each touch is a tiny lock; nothing here ever waits on WPF.
/// </summary>
public sealed class DecayingPeak(TimeProvider clock, TimeSpan halfLife)
{
    private readonly object gate = new();
    private float held;
    private long stamp = clock.GetTimestamp();

    /// <summary>Records a new packet peak (0..1). It only raises the reading; it never lowers it.</summary>
    public void Offer(float peak)
    {
        if (!(peak > 0f))
        {
            return;
        }

        lock (gate)
        {
            var now = clock.GetTimestamp();
            held = Math.Max(Math.Min(peak, 1f), Decayed(now));
            stamp = now;
        }
    }

    /// <summary>The peak now: the held value decayed by the time since it was last raised.</summary>
    public float Current
    {
        get
        {
            lock (gate)
            {
                return Decayed(clock.GetTimestamp());
            }
        }
    }

    private float Decayed(long now)
    {
        if (held <= 0f)
        {
            return 0f;
        }

        var elapsed = clock.GetElapsedTime(stamp, now);
        if (elapsed <= TimeSpan.Zero)
        {
            return held;
        }

        var value = (float)(held * Math.Pow(0.5, elapsed / halfLife));
        return value < 1e-6f ? 0f : value;
    }
}
