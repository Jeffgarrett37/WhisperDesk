using System.Text;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription;

/// <summary>
/// Pure text-editing helpers behind the transcript reading view's paragraph editing and its
/// find/replace commands.
/// </summary>
/// <remarks>
/// Only <see cref="TranscriptSegment.Text"/> is ever written. <see cref="TranscriptSegment.OriginalText"/>
/// is deliberately left untouched, so a correction or a redaction stays auditable against what
/// Whisper actually produced, and so the timeline (<see cref="TranscriptSegment.Start"/>/
/// <see cref="TranscriptSegment.End"/>, speaker assignment, subtitle cues) is never disturbed by
/// an edit.
/// </remarks>
public static class TranscriptTextEditing
{
    /// <summary>The character <see cref="TranscriptSpeakers.GroupIntoTurns"/> joins a turn's segment texts with.</summary>
    private const char TurnSeparator = ' ';

    /// <summary>
    /// Writes an edited speaker-turn paragraph back over the segments that produced it, so a
    /// reading-view edit keeps per-segment timing instead of collapsing a turn into one segment.
    /// </summary>
    /// <remarks>
    /// The paragraph is rebuilt exactly the way <see cref="TranscriptSpeakers.GroupIntoTurns"/>
    /// builds it (each segment's text trimmed, blank segments skipped, joined with one space), then
    /// the edit is located as the single changed span between the common prefix and common suffix
    /// of the old and new paragraph. That span is mapped back onto the segments it covers: the
    /// first covered segment receives the replacement text, and any further covered segment is
    /// emptied. A spelling fix or a redaction inside one segment therefore touches only that
    /// segment; only an edit that spans a segment boundary merges text into the earlier one.
    /// </remarks>
    /// <returns><see langword="true"/> when at least one segment's text changed.</returns>
    public static bool ApplyTurnEdit(IReadOnlyList<TranscriptSegment> segments, string editedText)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(editedText);

        if (segments.Count == 0)
        {
            return false;
        }

        var spans = BuildSpans(segments);
        if (spans.Count == 0)
        {
            // Every segment in the turn is already blank, so there is no span structure to preserve:
            // the whole edited paragraph belongs to the first segment.
            if (string.IsNullOrEmpty(editedText))
            {
                return false;
            }

            segments[0].Text = editedText;
            return true;
        }

        var original = string.Join(TurnSeparator, spans.Select(span => span.Text));
        if (string.Equals(original, editedText, StringComparison.Ordinal))
        {
            return false;
        }

        var prefix = CommonPrefixLength(original, editedText);
        var suffix = CommonSuffixLength(original, editedText, Math.Min(original.Length, editedText.Length) - prefix);
        var replacement = editedText[prefix..(editedText.Length - suffix)];
        var removedEnd = original.Length - suffix;

        var first = FindSpan(spans, prefix);
        var last = Math.Max(FindSpan(spans, removedEnd), first);

        var head = spans[first].Text[..Math.Clamp(prefix - spans[first].Start, 0, spans[first].Text.Length)];
        var tail = spans[last].Text[Math.Clamp(removedEnd - spans[last].Start, 0, spans[last].Text.Length)..];
        segments[spans[first].Index].Text = head + replacement + tail;
        for (var index = first + 1; index <= last; index++)
        {
            segments[spans[index].Index].Text = string.Empty;
        }

        return true;
    }

    /// <summary>
    /// Replaces every <paramref name="find"/> occurrence in <paramref name="text"/>, matching
    /// case-insensitively with <see cref="StringComparison.OrdinalIgnoreCase"/> — the same
    /// comparison the transcript view's highlighting and the library's
    /// <see cref="Search.TranscriptSearch"/> use, so what is highlighted is exactly what is replaced.
    /// </summary>
    /// <param name="count">The number of occurrences replaced.</param>
    public static string Replace(string text, string find, string replacement, out int count)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(replacement);

        count = 0;
        if (find.Length == 0)
        {
            return text;
        }

        var builder = new StringBuilder();
        var position = 0;
        while (position <= text.Length - find.Length)
        {
            var match = text.IndexOf(find, position, StringComparison.OrdinalIgnoreCase);
            if (match < 0)
            {
                break;
            }

            builder.Append(text, position, match - position).Append(replacement);
            // Resume after the replacement, never inside it, so a replacement that contains the
            // search text (for example "Jon" -> "Jonathan") cannot be matched again.
            position = match + find.Length;
            count++;
        }

        return count == 0 ? text : builder.Append(text, position, text.Length - position).ToString();
    }

    /// <summary>
    /// Replaces the first <paramref name="find"/> occurrence in <paramref name="text"/>, for a
    /// "replace this match, then move on" command.
    /// </summary>
    public static string ReplaceFirst(string text, string find, string replacement, out bool replaced)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(replacement);

        replaced = false;
        if (find.Length == 0)
        {
            return text;
        }

        var match = text.IndexOf(find, StringComparison.OrdinalIgnoreCase);
        if (match < 0)
        {
            return text;
        }

        replaced = true;
        return string.Concat(text.AsSpan(0, match), replacement, text.AsSpan(match + find.Length));
    }

    private static List<Span> BuildSpans(IReadOnlyList<TranscriptSegment> segments)
    {
        var spans = new List<Span>(segments.Count);
        var position = 0;
        for (var index = 0; index < segments.Count; index++)
        {
            var trimmed = segments[index].Text.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (spans.Count > 0)
            {
                position++;
            }

            spans.Add(new Span(index, trimmed, position));
            position += trimmed.Length;
        }

        return spans;
    }

    /// <summary>The first span that reaches <paramref name="offset"/>; a separator offset belongs to the span before it.</summary>
    private static int FindSpan(List<Span> spans, int offset)
    {
        for (var index = 0; index < spans.Count; index++)
        {
            if (offset <= spans[index].Start + spans[index].Text.Length)
            {
                return index;
            }
        }

        return spans.Count - 1;
    }

    private static int CommonPrefixLength(string left, string right)
    {
        var limit = Math.Min(left.Length, right.Length);
        var length = 0;
        while (length < limit && left[length] == right[length])
        {
            length++;
        }

        return length;
    }

    private static int CommonSuffixLength(string left, string right, int limit)
    {
        var length = 0;
        while (length < limit && left[left.Length - 1 - length] == right[right.Length - 1 - length])
        {
            length++;
        }

        return length;
    }

    private readonly record struct Span(int Index, string Text, int Start);
}
