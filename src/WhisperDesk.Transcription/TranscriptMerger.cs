using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription;

public static class TranscriptMerger
{
    public static IReadOnlyList<TranscriptSegment> Merge(
        IEnumerable<TranscriptSegment>? microphoneSegments,
        IEnumerable<TranscriptSegment>? computerSegments) =>
        (microphoneSegments ?? [])
        .Concat(computerSegments ?? [])
        .OrderBy(segment => segment.Start)
        .ThenBy(segment => segment.End)
        .ThenBy(segment => segment.Source)
        .ToArray();
}
