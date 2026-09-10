namespace WhisperDesk.Audio.Recovery;

/// <summary>
/// Result of a single startup recovery pass over every interrupted recording folder.
/// </summary>
/// <param name="RecoveredCount">Folders repaired and finalized to <c>Completed</c> with a regenerated mix.</param>
/// <param name="FailedCount">Folders that had no usable source audio and were marked <c>Error</c> instead.</param>
public readonly record struct RecordingRecoveryOutcome(int RecoveredCount, int FailedCount)
{
    public bool AnyRecovered => RecoveredCount > 0;
}

public interface IRecordingRecoveryService
{
    /// <summary>
    /// Repairs the WAV headers of every interrupted recording, regenerates each <c>mix.wav</c> with the
    /// existing synchronized mixer, and finalizes the metadata. One unrecoverable folder never aborts the
    /// others. Callers should still guard the whole call so recovery can never abort application startup.
    /// </summary>
    Task<RecordingRecoveryOutcome> RecoverInterruptedRecordingsAsync(CancellationToken cancellationToken = default);
}
