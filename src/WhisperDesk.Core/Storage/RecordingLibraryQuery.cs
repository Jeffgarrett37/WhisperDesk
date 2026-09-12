using WhisperDesk.Core.Models;

namespace WhisperDesk.Core.Storage;

public static class RecordingLibraryQuery
{
    public static IReadOnlyList<RecordingCatalogItem> Apply(
        IEnumerable<RecordingCatalogItem> recordings,
        string? search,
        RecordingSortOrder order,
        IReadOnlyCollection<string>? selectedTags = null,
        IReadOnlySet<string>? transcriptMatchIds = null)
    {
        ArgumentNullException.ThrowIfNull(recordings);
        var query = recordings.AsEnumerable();

        var trimmed = search?.Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            query = query.Where(item =>
                item.DisplayName.Contains(trimmed, StringComparison.CurrentCultureIgnoreCase) ||
                (transcriptMatchIds is not null && transcriptMatchIds.Contains(item.Metadata.Id)));
        }

        if (selectedTags is { Count: > 0 })
        {
            query = query.Where(item => RecordingTags.ContainsAny(item.Metadata.Tags, selectedTags));
        }

        query = order == RecordingSortOrder.Oldest
            ? query.OrderBy(item => item.Metadata.CreatedAt)
            : query.OrderByDescending(item => item.Metadata.CreatedAt);

        return query.ToArray();
    }
}
