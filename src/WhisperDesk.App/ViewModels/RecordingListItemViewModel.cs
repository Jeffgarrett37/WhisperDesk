using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

public sealed partial class RecordingListItemViewModel : ObservableObject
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

    public string NameLabel => Item.DisplayName;

    [ObservableProperty]
    private TranscriptStatus? transcriptStatus;

    public bool HasTranscriptStatus => TranscriptStatus is not null;

    public string TranscriptStatusLabel => TranscriptStatus switch
    {
        Transcription.Models.TranscriptStatus.Complete => "Transcribed",
        Transcription.Models.TranscriptStatus.Partial => "Partial transcript",
        _ => string.Empty,
    };

    public void Refresh()
    {
        OnPropertyChanged(nameof(NameLabel));
        OnPropertyChanged(nameof(DateLabel));
        OnPropertyChanged(nameof(TimeLabel));
        OnPropertyChanged(nameof(DurationLabel));
    }

    partial void OnTranscriptStatusChanged(TranscriptStatus? value)
    {
        _ = value;
        OnPropertyChanged(nameof(HasTranscriptStatus));
        OnPropertyChanged(nameof(TranscriptStatusLabel));
    }

    internal static string FormatDuration(TimeSpan duration) => duration.TotalHours >= 1
        ? duration.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
        : duration.ToString(@"m\:ss", CultureInfo.InvariantCulture);
}
