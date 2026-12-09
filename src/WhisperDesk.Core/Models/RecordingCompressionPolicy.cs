namespace WhisperDesk.Core.Models;

/// <summary>Which of a recording's three tracks a compression target is.</summary>
public enum CompressionTrack
{
    Microphone,
    Computer,
    Mix,
}

/// <summary>One WAV file of a recording that should be replaced by a FLAC file.</summary>
public sealed record CompressionTarget(CompressionTrack Track, string WavFileName)
{
    /// <summary>The FLAC file name that replaces <see cref="WavFileName"/> (same stem, <c>.flac</c> extension).</summary>
    public string FlacFileName => RecordingCompressionPolicy.FlacNameFor(WavFileName);
}

/// <summary>
/// The pure rules for lossless compression of old recordings: which recordings are old enough, and which of
/// their files may be replaced. Names always come from the recording's metadata, never from hard-coded
/// <c>mic.wav</c>/<c>computer.wav</c>/<c>mix.wav</c>, so a recording that is already partly or fully FLAC is
/// handled by the same rules.
/// </summary>
public static class RecordingCompressionPolicy
{
    public const int MinimumDays = 1;

    public const int MaximumDays = 365;

    public const int DefaultDays = 14;

    public static int ClampDays(int days) => Math.Clamp(days, MinimumDays, MaximumDays);

    /// <summary>A completed recording is old enough once its age is strictly more than <paramref name="days"/> days.</summary>
    public static bool IsOldEnough(RecordingMetadata metadata, DateTimeOffset now, int days)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return now - metadata.CreatedAt > TimeSpan.FromDays(ClampDays(days));
    }

    /// <summary>
    /// The WAV files of <paramref name="metadata"/> that qualify: only a <see cref="RecordingState.Completed"/>
    /// recording older than <paramref name="days"/>, only files the metadata names that still end in <c>.wav</c>,
    /// and never the imported original (<see cref="ImportedAudioMetadata.ManagedFile"/>). Order: microphone,
    /// computer, mix.
    /// </summary>
    public static IReadOnlyList<CompressionTarget> SelectTargets(RecordingMetadata metadata, DateTimeOffset now, int days)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (metadata.State != RecordingState.Completed || !IsOldEnough(metadata, now, days))
        {
            return [];
        }

        var targets = new List<CompressionTarget>(3);
        void Add(CompressionTrack track, string? fileName)
        {
            if (!IsCompressibleWavName(fileName) ||
                string.Equals(fileName, metadata.ImportedAudio?.ManagedFile, StringComparison.OrdinalIgnoreCase) ||
                targets.Any(existing => string.Equals(existing.WavFileName, fileName, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            targets.Add(new CompressionTarget(track, fileName!));
        }

        Add(CompressionTrack.Microphone, metadata.Microphone.File);
        Add(CompressionTrack.Computer, metadata.ComputerAudio.File);
        Add(CompressionTrack.Mix, metadata.MixFile);
        return targets;
    }

    /// <summary>A plain file name (no directory part) with a <c>.wav</c> extension.</summary>
    public static bool IsCompressibleWavName(string? fileName) =>
        !string.IsNullOrWhiteSpace(fileName) &&
        string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal) &&
        string.Equals(Path.GetExtension(fileName), ".wav", StringComparison.OrdinalIgnoreCase);

    public static string FlacNameFor(string wavFileName) => Path.ChangeExtension(wavFileName, ".flac");

    /// <summary>The temporary name an encode writes to before it is verified and renamed. It ends in <c>.flac</c> because Media Foundation picks the container from the extension.</summary>
    public static string PartNameFor(string wavFileName) => Path.GetFileNameWithoutExtension(wavFileName) + PartSuffix;

    /// <summary>Marks an unfinished encode; any file in a recording folder ending with this is stray and safe to delete.</summary>
    public const string PartSuffix = ".part.flac";
}
