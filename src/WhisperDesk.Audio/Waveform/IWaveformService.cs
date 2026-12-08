namespace WhisperDesk.Audio.Waveform;

/// <summary>
/// Reduces an audio file to a fixed number of peak values for the completed-recording player's
/// waveform. The file is streamed once, never loaded whole, and nothing is ever written next to it.
/// </summary>
public interface IWaveformService
{
    /// <summary>
    /// Returns <paramref name="bucketCount"/> peak values, each 0..1 (the largest absolute sample, over
    /// every channel, in that slice of the file). The result is cached in memory by
    /// <paramref name="recordingId"/>; a cancelled call caches nothing.
    /// </summary>
    Task<IReadOnlyList<float>> GetPeaksAsync(
        string recordingId,
        string filePath,
        int bucketCount,
        CancellationToken cancellationToken = default);

    /// <summary>Forgets the cached peaks of a recording (after it is deleted).</summary>
    void Forget(string recordingId);
}
