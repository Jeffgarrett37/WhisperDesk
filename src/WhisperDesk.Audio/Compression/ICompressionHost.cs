namespace WhisperDesk.Audio.Compression;

/// <summary>What the compression service asks the application before and while it works: is it idle, and which recording is open.</summary>
public interface ICompressionActivityGate
{
    /// <summary>
    /// True only when nothing else needs the disk or CPU: no recording is being prepared, made or stopped,
    /// nothing is transcribing or downloading, and no library action is running. Polled from a background thread.
    /// </summary>
    bool IsIdle { get; }

    /// <summary>The recording open in the player and transcript view, which compression must leave alone; null when none.</summary>
    string? OpenRecordingId { get; }
}

/// <summary>The application side of the scheduler: the activity gate plus the two settings that drive it.</summary>
public interface ICompressionHost : ICompressionActivityGate
{
    /// <summary>"Compress recordings older than N days" is switched on.</summary>
    bool IsEnabled { get; }

    /// <summary>N, in days (clamped to 1-365 when used).</summary>
    int OlderThanDays { get; }
}

/// <summary>Raised after a recording's metadata names a FLAC file in place of a WAV, so open views can follow the new names.</summary>
public sealed class RecordingFilesChangedEventArgs(string recordingId, string? microphoneFile, string? computerFile, string? mixFile) : EventArgs
{
    public string RecordingId { get; } = recordingId;

    public string? MicrophoneFile { get; } = microphoneFile;

    public string? ComputerFile { get; } = computerFile;

    public string? MixFile { get; } = mixFile;
}

/// <summary>The outcome of one compression pass.</summary>
public sealed record CompressionRunResult(
    int RecordingsCompressed,
    int FilesCompressed,
    int FilesFailed,
    long BytesSaved,
    bool EncoderAvailable,
    bool Interrupted)
{
    public static CompressionRunResult EncoderUnavailable { get; } = new(0, 0, 0, 0, false, false);

    /// <summary>One line for Settings, for example "Compressed 3 recordings, saved 1.2 GB."</summary>
    public string Describe()
    {
        if (!EncoderAvailable)
        {
            return "FLAC encoder not available on this PC.";
        }

        var text = FilesCompressed == 0
            ? FilesFailed == 0 ? "No recordings needed compressing." : string.Empty
            : $"Compressed {RecordingsCompressed} {(RecordingsCompressed == 1 ? "recording" : "recordings")}, saved {FormatBytes(BytesSaved)}.";

        if (FilesFailed > 0)
        {
            var failed = $"{FilesFailed} {(FilesFailed == 1 ? "file" : "files")} could not be compressed and {(FilesFailed == 1 ? "was" : "were")} left as WAV.";
            text = text.Length == 0 ? failed : $"{text} {failed}";
        }

        return Interrupted ? $"{text} Paused because WhisperDesk became busy; it resumes when idle.".TrimStart() : text;
    }

    public static string FormatBytes(long bytes)
    {
        const double Kilo = 1024d;
        var value = Math.Max(0, bytes);
        return value switch
        {
            >= (long)(Kilo * Kilo * Kilo) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value / (Kilo * Kilo * Kilo):0.0} GB"),
            >= (long)(Kilo * Kilo) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value / (Kilo * Kilo):0.0} MB"),
            _ => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value / Kilo:0.0} KB"),
        };
    }
}

public interface IRecordingCompressionService
{
    /// <summary>Raised on a background thread after each file is switched over to FLAC.</summary>
    event EventHandler<RecordingFilesChangedEventArgs>? RecordingFilesChanged;

    /// <summary>
    /// One pass over the library: clears stray files, then compresses every qualifying recording older than
    /// <paramref name="olderThanDays"/> days, one file at a time, while <paramref name="gate"/> stays idle.
    /// Never throws for a per-file failure (the WAV and metadata are left alone); throws
    /// <see cref="OperationCanceledException"/> only when <paramref name="cancellationToken"/> is canceled.
    /// </summary>
    Task<CompressionRunResult> RunAsync(int olderThanDays, ICompressionActivityGate gate, CancellationToken cancellationToken);
}
