namespace WhisperDesk.Audio.Playback;

/// <summary>The playback speeds the speed button cycles through, and how an arbitrary rate snaps to one.</summary>
public static class PlaybackRates
{
    /// <summary>The allowed rates in button-cycle order: 1.0 → 1.25 → 1.5 → 2.0 → 0.75 → 1.0.</summary>
    public static IReadOnlyList<double> CycleOrder { get; } = [1.0, 1.25, 1.5, 2.0, 0.75];

    public const double Normal = 1.0;

    /// <summary>The allowed rate nearest <paramref name="rate"/> (NaN and non-positive values give 1.0).</summary>
    public static double Snap(double rate)
    {
        if (double.IsNaN(rate) || rate <= 0)
        {
            return Normal;
        }

        var best = Normal;
        var bestDistance = double.MaxValue;
        foreach (var candidate in CycleOrder)
        {
            var distance = Math.Abs(candidate - rate);
            if (distance < bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>The rate after <paramref name="current"/> in the cycle (an unknown rate snaps first).</summary>
    public static double Next(double current)
    {
        var index = CycleOrder.ToList().IndexOf(Snap(current));
        return CycleOrder[(index + 1) % CycleOrder.Count];
    }

    /// <summary>The button label for a rate: "1.0×", "1.25×", "1.5×", "2.0×", "0.75×".</summary>
    public static string Label(double rate) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Snap(rate):0.0#}×");
}
