using System.Globalization;
using WhisperDesk.Core.Models;

namespace WhisperDesk.App.ViewModels;

public sealed class RecordingListItemViewModel
{
    public RecordingListItemViewModel(RecordingCatalogItem item)
    {
        Item = item;
    }

    public RecordingCatalogItem Item { get; }

    public string DateLabel => Item.Metadata.CreatedAt.LocalDateTime.Date == DateTime.Today
        ? "Today"
        : Item.Metadata.CreatedAt.LocalDateTime.ToString("MMM d", CultureInfo.CurrentCulture);

    public string TimeLabel => Item.Metadata.CreatedAt.LocalDateTime.ToString("h:mm tt", CultureInfo.CurrentCulture);

    public string DurationLabel => FormatDuration(Item.Duration);

    internal static string FormatDuration(TimeSpan duration) => duration.TotalHours >= 1
        ? duration.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
        : duration.ToString(@"m\:ss", CultureInfo.InvariantCulture);
}
