namespace WhisperDesk.Core.Models;

/// <summary>
/// Pure helpers for free-form recording tags: normalization rules, a seeded suggestion list, tag
/// filtering, and the tag summary used to build the sidebar's filter chips. No I/O.
/// </summary>
public static class RecordingTags
{
    /// <summary>Tags longer than this are truncated during <see cref="Normalize(IEnumerable{string?})"/>.</summary>
    public const int MaxTagLength = 40;

    /// <summary>A small seeded vocabulary offered alongside whatever tags already exist in the library.</summary>
    public static readonly IReadOnlyList<string> DefaultSuggestions =
        ["Interview", "Sermon", "Podcast", "Meeting", "Lecture", "Voice note"];

    /// <summary>
    /// Normalizes free-form tag input for storage: trims each tag, collapses internal whitespace
    /// runs to a single space, drops empty results, caps length at <see cref="MaxTagLength"/>, and
    /// de-duplicates case-insensitively while keeping the first-seen casing and insertion order.
    /// </summary>
    public static IReadOnlyList<string> Normalize(IEnumerable<string?> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags)
        {
            if (tag is null)
            {
                continue;
            }

            var collapsed = CollapseWhitespace(tag.Trim());
            if (collapsed.Length == 0)
            {
                continue;
            }

            if (collapsed.Length > MaxTagLength)
            {
                collapsed = collapsed[..MaxTagLength];
            }

            if (seen.Add(collapsed))
            {
                result.Add(collapsed);
            }
        }

        return result;
    }

    /// <summary>True when any tag in <paramref name="selected"/> matches (<see cref="StringComparison.OrdinalIgnoreCase"/>) any tag in <paramref name="tags"/>.</summary>
    public static bool ContainsAny(IReadOnlyList<string> tags, IReadOnlyCollection<string> selected)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(selected);

        if (selected.Count == 0 || tags.Count == 0)
        {
            return false;
        }

        foreach (var tag in tags)
        {
            foreach (var candidate in selected)
            {
                if (string.Equals(tag, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The distinct tags across <paramref name="recordings"/> with their occurrence counts, using
    /// each tag's first-seen casing, sorted by tag name (<see cref="StringComparer.OrdinalIgnoreCase"/>).
    /// </summary>
    public static IReadOnlyList<(string Tag, int Count)> Summarize(IEnumerable<RecordingCatalogItem> recordings)
    {
        ArgumentNullException.ThrowIfNull(recordings);

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var firstSeenCasing = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var recording in recordings)
        {
            foreach (var tag in recording.Metadata.Tags)
            {
                if (string.IsNullOrWhiteSpace(tag))
                {
                    continue;
                }

                if (!firstSeenCasing.ContainsKey(tag))
                {
                    firstSeenCasing[tag] = tag;
                }

                counts[tag] = counts.TryGetValue(tag, out var count) ? count + 1 : 1;
            }
        }

        return counts
            .Select(pair => (Tag: firstSeenCasing[pair.Key], Count: pair.Value))
            .OrderBy(entry => entry.Tag, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string CollapseWhitespace(string value)
    {
        if (value.Length == 0)
        {
            return value;
        }

        var builder = new System.Text.StringBuilder(value.Length);
        var lastWasSpace = false;
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace)
                {
                    builder.Append(' ');
                }

                lastWasSpace = true;
            }
            else
            {
                builder.Append(ch);
                lastWasSpace = false;
            }
        }

        return builder.ToString();
    }
}
