using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// Turns sherpa-onnx's 0-based cluster indices into the stable, human-readable speaker ids a
/// transcript stores (<c>computer-1</c>, <c>imported-2</c>, ...). Shared by the transcription engine
/// and by <see cref="ISpeakerReidentifier"/> so both number speakers identically.
/// </summary>
public static class SpeakerClusterIds
{
    /// <summary>The id prefix for a diarized source: <c>computer</c> or <c>imported</c>.</summary>
    public static string PrefixFor(TranscriptSource source) =>
        source == TranscriptSource.Computer ? "computer" : "imported";

    /// <summary>
    /// Builds a closure that assigns a stable speaker id to each distinct cluster index the first time
    /// it is seen. Called by <see cref="SpeakerAssigner.Assign"/> in segment (time) order, so ids come
    /// out numbered by order of first appearance: <c>{prefix}-1</c>, <c>{prefix}-2</c>, ... Numbers for
    /// which <paramref name="isReserved"/> returns true are skipped (used when some ids are already
    /// taken, for example by speakers a re-run is keeping).
    /// </summary>
    public static Func<int, string> CreateMapper(string prefix, Func<string, bool>? isReserved = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        var idsByCluster = new Dictionary<int, string>();
        var nextNumber = 1;
        return cluster =>
        {
            if (!idsByCluster.TryGetValue(cluster, out var id))
            {
                do
                {
                    id = $"{prefix}-{nextNumber++}";
                }
                while (isReserved?.Invoke(id) == true);

                idsByCluster[cluster] = id;
            }

            return id;
        };
    }
}
