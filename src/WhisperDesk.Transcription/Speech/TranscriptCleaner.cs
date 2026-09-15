using System.Text;
using System.Text.RegularExpressions;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speech;

/// <summary>Per-rule drop counts from <see cref="TranscriptCleaner.Clean"/>, for logging only (never the text).</summary>
public sealed record TranscriptCleanReport(int Stubs, int Duplicates, int Repeats, int SilencePhrases)
{
    public int Dropped => Stubs + Duplicates + Repeats + SilencePhrases;
}

/// <summary>
/// Pure post-filter that removes whisper.cpp hallucination artefacts from one track's segments,
/// applied per track before <see cref="Speakers.SpeakerAssigner.Assign"/> so hallucinations never
/// receive speaker ids or shift cluster numbering. Applies four rules in order; each rule sees only
/// the segments the earlier rules kept. Input order is preserved.
/// </summary>
public static class TranscriptCleaner
{
    /// <summary>Segments shorter than this are timestamp-token stub artefacts, never real speech.</summary>
    private static readonly TimeSpan StubThreshold = TimeSpan.FromMilliseconds(100);

    /// <summary>How close an exact-duplicate segment's Start must be to the prior kept segment's End.</summary>
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromMilliseconds(250);

    /// <summary>A run of at least this many consecutive identical segments is a repetition loop, not real speech.</summary>
    private const int RepeatRunLength = 3;

    private static readonly HashSet<string> SilencePhrases = new(StringComparer.Ordinal)
    {
        "thank you",
        "thanks",
        "you",
        "thanks for watching",
        "subtitles by the amaraorg community",
        "bye",
        string.Empty,
    };

    public static IReadOnlyList<TranscriptSegment> Clean(
        IReadOnlyList<TranscriptSegment> segments,
        IReadOnlyList<SpeechSpan>? speechSpans,
        out TranscriptCleanReport report)
    {
        ArgumentNullException.ThrowIfNull(segments);

        var afterStubs = RemoveStubs(segments, out var stubs);
        var afterDuplicates = RemoveAdjacentDuplicates(afterStubs, out var duplicates);
        var afterRepeats = CollapseRepeats(afterDuplicates, out var repeats);
        var afterSilencePhrases = RemoveSilencePhrases(afterRepeats, speechSpans, out var silencePhrases);

        report = new TranscriptCleanReport(stubs, duplicates, repeats, silencePhrases);
        return afterSilencePhrases;
    }

    private static List<TranscriptSegment> RemoveStubs(IReadOnlyList<TranscriptSegment> segments, out int dropped)
    {
        var kept = new List<TranscriptSegment>(segments.Count);
        dropped = 0;
        foreach (var segment in segments)
        {
            if (segment.End - segment.Start < StubThreshold)
            {
                dropped++;
                continue;
            }

            kept.Add(segment);
        }

        return kept;
    }

    private static List<TranscriptSegment> RemoveAdjacentDuplicates(List<TranscriptSegment> segments, out int dropped)
    {
        var kept = new List<TranscriptSegment>(segments.Count);
        dropped = 0;
        TranscriptSegment? lastKept = null;
        foreach (var segment in segments)
        {
            if (lastKept is not null
                && Normalize(segment.Text) == Normalize(lastKept.Text)
                && (segment.Start - lastKept.End).Duration() <= DuplicateWindow)
            {
                dropped++;
                continue;
            }

            kept.Add(segment);
            lastKept = segment;
        }

        return kept;
    }

    private static List<TranscriptSegment> CollapseRepeats(List<TranscriptSegment> segments, out int dropped)
    {
        var kept = new List<TranscriptSegment>(segments.Count);
        dropped = 0;
        var index = 0;
        while (index < segments.Count)
        {
            var runStart = index;
            var normalized = Normalize(segments[runStart].Text);
            var runEnd = runStart + 1;
            while (runEnd < segments.Count && Normalize(segments[runEnd].Text) == normalized)
            {
                runEnd++;
            }

            var runLength = runEnd - runStart;
            kept.Add(segments[runStart]);
            if (runLength >= RepeatRunLength)
            {
                dropped += runLength - 1;
            }
            else
            {
                for (var i = runStart + 1; i < runEnd; i++)
                {
                    kept.Add(segments[i]);
                }
            }

            index = runEnd;
        }

        return kept;
    }

    private static List<TranscriptSegment> RemoveSilencePhrases(
        List<TranscriptSegment> segments,
        IReadOnlyList<SpeechSpan>? speechSpans,
        out int dropped)
    {
        dropped = 0;
        if (speechSpans is null)
        {
            return segments;
        }

        var kept = new List<TranscriptSegment>(segments.Count);
        foreach (var segment in segments)
        {
            if (SilencePhrases.Contains(Normalize(segment.Text)) && !OverlapsAnySpan(segment, speechSpans))
            {
                dropped++;
                continue;
            }

            kept.Add(segment);
        }

        return kept;
    }

    private static bool OverlapsAnySpan(TranscriptSegment segment, IReadOnlyList<SpeechSpan> spans)
    {
        foreach (var span in spans)
        {
            if (span.Start < segment.End && span.End > segment.Start)
            {
                return true;
            }
        }

        return false;
    }

    private static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (char.IsPunctuation(ch) || char.IsSymbol(ch))
            {
                continue;
            }

            builder.Append(char.IsWhiteSpace(ch) ? ' ' : char.ToLowerInvariant(ch));
        }

        return CollapseWhitespace.Replace(builder.ToString(), " ").Trim();
    }

    private static readonly Regex CollapseWhitespace = new(@"\s+", RegexOptions.Compiled);
}
