using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WhisperDesk.App.Services;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Search;

namespace WhisperDesk.App.ViewModels;

/// <summary>The colour family of a chip on a library row; the view maps each to a theme chip style.</summary>
public enum RowChipKind
{
    Neutral,
    Accent,
    Success,
    Warning,
}

/// <summary>One chip on a library row.</summary>
public sealed record RowChip(string Text, RowChipKind Kind);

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

    /// <summary>The row's meta line, "30 Nov 15:31 · 5m 09s".</summary>
    public string MetaLabel => FormatMeta(Item.Metadata.CreatedAt.LocalDateTime, Item.Duration);

    public string DurationLabel => FormatDuration(Item.Duration);

    public string NameLabel => Item.DisplayName;

    public bool IsRecovered => Item.Metadata.Recovered;

    public string RecoveredLabel => "Recovered";

    public bool IsImported => Item.Metadata.ImportedAudio is not null;

    /// <summary>True for the row of the recording that is open, so the list can raise it.</summary>
    [ObservableProperty]
    private bool isCurrent;

    [ObservableProperty]
    private TranscriptStatus? transcriptStatus;

    /// <summary>True while this recording is being transcribed right now.</summary>
    [ObservableProperty]
    private bool isTranscribing;

    /// <summary>Live transcription progress (0..1), or null while it is not known yet.</summary>
    [ObservableProperty]
    private double? transcribingFraction;

    /// <summary>This recording's mark in the batch transcription queue (Queued, Done, Failed), or null when it is not part of this batch.</summary>
    [ObservableProperty]
    private QueueItemState? queueState;

    /// <summary>Whether the row's batch-selection box is ticked (the library's Select mode).</summary>
    [ObservableProperty]
    private bool isBatchSelected;

    partial void OnQueueStateChanged(QueueItemState? value)
    {
        _ = value;
        OnPropertyChanged(nameof(Chips));
    }

    public bool HasTranscriptStatus => TranscriptStatus is not null;

    public string TranscriptStatusLabel => TranscriptStatus switch
    {
        Transcription.Models.TranscriptStatus.Complete => "Transcribed",
        Transcription.Models.TranscriptStatus.Partial => "Partial transcript",
        _ => string.Empty,
    };

    /// <summary>
    /// The chips under the title, in order: Recovered (when the recording was repaired), the transcript
    /// status (always exactly one), one neutral chip per tag, then Imported for an imported file.
    /// </summary>
    public IReadOnlyList<RowChip> Chips
    {
        get
        {
            var chips = new List<RowChip>(4);
            if (IsRecovered)
            {
                chips.Add(new RowChip(RecoveredLabel, RowChipKind.Warning));
            }

            chips.Add(StatusChip(IsTranscribing, TranscribingFraction, TranscriptStatus, QueueState));
            foreach (var tag in TagLabels)
            {
                chips.Add(new RowChip(tag, RowChipKind.Neutral));
            }

            if (IsImported)
            {
                chips.Add(new RowChip("Imported", RowChipKind.Neutral));
            }

            return chips;
        }
    }

    /// <summary>
    /// Transcribing (accent, with a live percentage when known) beats everything; otherwise a complete
    /// transcript is success, a partial one is a warning, and none at all is a neutral "No transcript".
    /// </summary>
    public static RowChip StatusChip(bool isTranscribing, double? fraction, TranscriptStatus? status, QueueItemState? queueState = null)
    {
        if (isTranscribing)
        {
            return fraction is { } value
                ? new RowChip(
                    string.Create(CultureInfo.InvariantCulture, $"Transcribing {(int)Math.Round(Math.Clamp(value, 0.0, 1.0) * 100)}%"),
                    RowChipKind.Accent)
                : new RowChip("Transcribing", RowChipKind.Accent);
        }

        // The batch queue's own marks (this batch only) win over the stored transcript status.
        switch (queueState)
        {
            case QueueItemState.Queued:
                return new RowChip("Queued", RowChipKind.Accent);
            case QueueItemState.Done:
                return new RowChip("Done", RowChipKind.Success);
            case QueueItemState.Failed:
                return new RowChip("Failed", RowChipKind.Warning);
            default:
                break;
        }

        return status switch
        {
            Transcription.Models.TranscriptStatus.Complete => new RowChip("Transcribed", RowChipKind.Success),
            Transcription.Models.TranscriptStatus.Partial => new RowChip("Partial transcript", RowChipKind.Warning),
            _ => new RowChip("No transcript", RowChipKind.Neutral),
        };
    }

    partial void OnTranscriptStatusChanged(TranscriptStatus? value)
    {
        _ = value;
        OnPropertyChanged(nameof(HasTranscriptStatus));
        OnPropertyChanged(nameof(TranscriptStatusLabel));
        OnPropertyChanged(nameof(Chips));
    }

    partial void OnIsTranscribingChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(Chips));
    }

    partial void OnTranscribingFractionChanged(double? value)
    {
        _ = value;
        OnPropertyChanged(nameof(Chips));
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

    /// <summary>"5m 09s", "1h 05m" or "42s": the long-hand length the library meta line uses.</summary>
    public static string FormatDurationWords(TimeSpan duration)
    {
        var total = (long)Math.Round(Math.Max(0, duration.TotalSeconds));
        var hours = total / 3600;
        var minutes = total % 3600 / 60;
        var seconds = total % 60;
        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}h {minutes:00}m")
            : minutes > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{minutes}m {seconds:00}s")
                : string.Create(CultureInfo.InvariantCulture, $"{seconds}s");
    }

    /// <summary>"30 Nov 15:31 · 5m 09s".</summary>
    public static string FormatMeta(DateTime created, TimeSpan duration) =>
        $"{created.ToString("d MMM HH:mm", CultureInfo.CurrentCulture)} · {FormatDurationWords(duration)}";
}
