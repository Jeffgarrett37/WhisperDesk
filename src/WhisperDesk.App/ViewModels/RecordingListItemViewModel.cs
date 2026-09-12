using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Search;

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

    public bool IsRecovered => Item.Metadata.Recovered;

    public string RecoveredLabel => "Recovered";

    [ObservableProperty]
    private TranscriptStatus? transcriptStatus;

    public bool HasTranscriptStatus => TranscriptStatus is not null;

    public string TranscriptStatusLabel => TranscriptStatus switch
    {
        Transcription.Models.TranscriptStatus.Complete => "Transcribed",
        Transcription.Models.TranscriptStatus.Partial => "Partial transcript",
        _ => string.Empty,
    };

    partial void OnTranscriptStatusChanged(TranscriptStatus? value)
    {
        _ = value;
        OnPropertyChanged(nameof(HasTranscriptStatus));
        OnPropertyChanged(nameof(TranscriptStatusLabel));
    }

    /// <summary>The recording's tags, in insertion order, straight from its metadata.</summary>
    public IReadOnlyList<string> TagLabels => Item.Metadata.Tags;

    public bool HasTags => TagLabels.Count > 0;

    /// <summary>
    /// Set by <see cref="MainWindowViewModel"/> when this recording matches the transcript-text
    /// half of a library search; <see langword="null"/> when there is no active search or this
    /// recording only matched (or didn't match) by name.
    /// </summary>
    [ObservableProperty]
    private TranscriptSearchHit? searchHit;

    public bool HasSearchHit => SearchHit is not null;

    public string SearchHitLabel => SearchHit switch
    {
        null => string.Empty,
        { MatchCount: 1 } hit => $"1 match · {FormatDuration(hit.FirstMatchStart)}",
        { } hit => $"{hit.MatchCount.ToString(CultureInfo.InvariantCulture)} matches · {FormatDuration(hit.FirstMatchStart)}",
    };

    public string SearchHitSnippet => SearchHit?.Snippet ?? string.Empty;

    partial void OnSearchHitChanged(TranscriptSearchHit? value)
    {
        _ = value;
        OnPropertyChanged(nameof(HasSearchHit));
        OnPropertyChanged(nameof(SearchHitLabel));
        OnPropertyChanged(nameof(SearchHitSnippet));
    }

    internal static string FormatDuration(TimeSpan duration) => duration.TotalHours >= 1
        ? duration.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
        : duration.ToString(@"m\:ss", CultureInfo.InvariantCulture);
}
