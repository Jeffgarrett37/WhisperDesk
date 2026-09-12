namespace WhisperDesk.Transcription.Search;

/// <summary>One segment's identity, timeline offset, and searchable text, as indexed by <see cref="TranscriptSearchIndex"/>.</summary>
public sealed record IndexedSegment(string Id, TimeSpan Start, string Text);

/// <summary>One recording's transcript search result: how many segments matched, when the first match starts, and a preview snippet around it.</summary>
public sealed record TranscriptSearchHit(string RecordingId, int MatchCount, TimeSpan FirstMatchStart, string Snippet);

/// <summary>
/// Pure, I/O-free matching over already-indexed transcript segments, so it is directly
/// unit-testable exactly like <see cref="Speakers.SpeakerAssigner"/>.
/// </summary>
public static class TranscriptSearch
{
    /// <summary>
    /// Counts the segments in <paramref name="segments"/> whose <see cref="IndexedSegment.Text"/>
    /// contains <paramref name="query"/> (<see cref="StringComparison.OrdinalIgnoreCase"/>), and
    /// builds a hit around the first match in time order. Returns <see langword="null"/> for a
    /// blank query or when nothing matches.
    /// </summary>
    public static TranscriptSearchHit? Find(string recordingId, IReadOnlyList<IndexedSegment> segments, string query)
    {
        ArgumentNullException.ThrowIfNull(recordingId);
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        var matchCount = 0;
        TimeSpan? firstMatchStart = null;
        string? snippet = null;
        foreach (var segment in segments)
        {
            var index = segment.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                continue;
            }

            matchCount++;
            if (firstMatchStart is null)
            {
                firstMatchStart = segment.Start;
                snippet = MakeSnippet(segment.Text, index, query.Length);
            }
        }

        return matchCount == 0 || firstMatchStart is null
            ? null
            : new TranscriptSearchHit(recordingId, matchCount, firstMatchStart.Value, snippet!);
    }

    /// <summary>
    /// Builds a trimmed preview of <paramref name="text"/> centered on the match at
    /// <paramref name="matchIndex"/>/<paramref name="matchLength"/>, keeping up to
    /// <paramref name="context"/> characters on each side. Line breaks are collapsed to spaces
    /// (one-for-one, so the character offsets stay valid) and an ellipsis marks either end that
    /// was cut off.
    /// </summary>
    public static string MakeSnippet(string text, int matchIndex, int matchLength, int context = 40)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (matchIndex < 0 || matchIndex > text.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(matchIndex));
        }

        var collapsed = CollapseLineBreaks(text);
        var start = Math.Max(0, matchIndex - context);
        var end = Math.Min(collapsed.Length, matchIndex + Math.Max(0, matchLength) + context);
        var snippet = collapsed[start..end].Trim();

        if (start > 0)
        {
            snippet = "…" + snippet;
        }

        if (end < collapsed.Length)
        {
            snippet += "…";
        }

        return snippet;
    }

    private static string CollapseLineBreaks(string text)
    {
        if (text.IndexOfAny(['\r', '\n']) < 0)
        {
            return text;
        }

        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] is '\r' or '\n')
            {
                chars[i] = ' ';
            }
        }

        return new string(chars);
    }
}
