namespace WhisperDesk.Audio.Capture;

/// <summary>
/// Notices a recording that has had no live source for too long. A recording whose every capture
/// device has dropped otherwise runs on as pure silence until someone looks (one real session ran another
/// 2 h 39 m that way). Pure and clock-agnostic: the caller supplies the session time and whether any
/// source is running, so the rules are testable without hardware or waiting.
/// </summary>
internal sealed class NoSourceWatchdog(TimeSpan? timeout = null)
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);

    private readonly TimeSpan limit = timeout ?? DefaultTimeout;
    private TimeSpan? deadSince;
    private bool fired;

    public TimeSpan Timeout => limit;

    /// <summary>
    /// Records the current state. Returns <see langword="true"/> exactly once, the first time every source
    /// has been stopped continuously for the whole timeout. Any live source resets the clock (and re-arms
    /// the watchdog, though a recording that has already been asked to stop is on its way out).
    /// </summary>
    public bool Update(bool anyLive, TimeSpan now)
    {
        if (anyLive)
        {
            deadSince = null;
            fired = false;
            return false;
        }

        deadSince ??= now;
        if (!fired && now - deadSince.Value >= limit)
        {
            fired = true;
            return true;
        }

        return false;
    }

    /// <summary>Time left before the recording is stopped, or <see langword="null"/> while any source is live.</summary>
    public TimeSpan? Remaining(TimeSpan now)
    {
        if (deadSince is null)
        {
            return null;
        }

        var remaining = limit - (now - deadSince.Value);
        return remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
    }
}
