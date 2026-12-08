namespace WhisperDesk.App.Controls;

/// <summary>One slice of a string split around search matches. <see cref="MatchIndex"/> is -1 for plain text.</summary>
public readonly record struct HighlightSpan(int Start, int Length, int MatchIndex)
{
    public bool IsMatch => MatchIndex >= 0;
}

/// <summary>
/// The pure part of match highlighting: where do the matches of a query fall in a piece of text.
/// Matching is a case-insensitive literal search (a query such as "a.b" or "(x" is plain text, not a
/// pattern). Matches are found left to right and never overlap, so "aa" in "aaa" is one match, not two.
/// </summary>
public static class HighlightSplitter
{
    public static IReadOnlyList<HighlightSpan> Split(string? text, string? query)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return [new HighlightSpan(0, text.Length, -1)];
        }

        var spans = new List<HighlightSpan>();
        var position = 0;
        var matchIndex = 0;
        while (position < text.Length)
        {
            var found = text.IndexOf(query, position, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                break;
            }

            if (found > position)
            {
                spans.Add(new HighlightSpan(position, found - position, -1));
            }

            spans.Add(new HighlightSpan(found, query.Length, matchIndex++));
            position = found + query.Length;
        }

        if (position < text.Length)
        {
            spans.Add(new HighlightSpan(position, text.Length - position, -1));
        }

        return spans;
    }
}
