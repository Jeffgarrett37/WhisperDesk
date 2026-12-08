using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Globalization;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

public partial class TranscriptSegmentViewModel : ObservableObject
{
    private readonly Func<string?, string> resolveSpeakerName;
    private readonly Func<string?, int>? resolveSpeakerColorIndex;

    /// <summary><see cref="HighlightIndex"/> for a row that does not hold the current search match (every match in it takes the lighter colour).</summary>
    public const int NoCurrentMatch = int.MaxValue;

    [ObservableProperty]
    private string text;

    [ObservableProperty]
    private string? speakerId;

    [ObservableProperty]
    private bool isMatch;

    [ObservableProperty]
    private bool isCurrentMatch;

    /// <summary>True for the segment that contains the current playback position (set by <see cref="TranscriptionViewModel"/> only when the playing row changes, never per tick).</summary>
    [ObservableProperty]
    private bool isPlaying;

    public TranscriptSegmentViewModel(
        TranscriptSegment segment,
        Func<string?, string> resolveSpeakerName,
        ObservableCollection<SpeakerViewModel> speakers,
        Func<string?, int>? resolveSpeakerColorIndex = null)
    {
        Segment = segment;
        text = segment.Text;
        speakerId = segment.SpeakerId;
        this.resolveSpeakerName = resolveSpeakerName;
        this.resolveSpeakerColorIndex = resolveSpeakerColorIndex;
        Speakers = speakers;
    }

    public TranscriptSegment Segment { get; }

    /// <summary>The segment as Whisper first wrote it. Never edited.</summary>
    public string OriginalText => Segment.OriginalText;

    /// <summary>The "view original" mode is on: <see cref="DisplayText"/> is <see cref="OriginalText"/> and the row cannot be edited.</summary>
    public bool IsShowingOriginal { get; private set; }

    /// <summary>What the read-only row shows: the edited <see cref="Text"/>, or <see cref="OriginalText"/> while viewing the original.</summary>
    public string DisplayText => IsShowingOriginal ? OriginalText : Text;

    public bool CanEdit => !IsShowingOriginal;

    /// <summary>The row is swapped for its text box (a click, or Enter/F2 on the selected row). Focus loss ends it.</summary>
    [ObservableProperty]
    private bool isEditing;

    /// <summary>The match that is the current one in <see cref="DisplayText"/>: the first when this is the current row, otherwise <see cref="NoCurrentMatch"/>.</summary>
    public int HighlightIndex => IsCurrentMatch ? 0 : NoCurrentMatch;

    /// <summary>Opens the row for editing. Not available while the original text is shown.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void BeginEdit() => IsEditing = true;

    /// <summary>Closes the editor, keeping whatever was typed.</summary>
    [RelayCommand]
    private void EndEdit() => IsEditing = false;

    /// <summary>Switches between the edited and the original text; ends any edit in progress.</summary>
    public void SetShowingOriginal(bool value)
    {
        if (IsShowingOriginal == value)
        {
            return;
        }

        IsShowingOriginal = value;
        if (value)
        {
            IsEditing = false;
        }

        OnPropertyChanged(nameof(IsShowingOriginal));
        OnPropertyChanged(nameof(DisplayText));
        OnPropertyChanged(nameof(CanEdit));
        BeginEditCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The parent view model's speaker list, bound to the reassignment ComboBox.</summary>
    public ObservableCollection<SpeakerViewModel> Speakers { get; }

    public string Id => Segment.Id;

    public string SourceLabel => Segment.Source.ToString();

    public string SpeakerName => resolveSpeakerName(SpeakerId);

    public int SpeakerColorIndex => resolveSpeakerColorIndex?.Invoke(SpeakerId) ?? 0;

    /// <summary>The gutter label, always hh:mm:ss as in the mock. Display only: copy and export format their own.</summary>
    public static string FormatTimestamp(TimeSpan value) => value.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);

    public string TimestampLabel => FormatTimestamp(Segment.Start);

    public bool HasEdit => !string.Equals(Text, Segment.OriginalText, StringComparison.Ordinal);

    /// <summary>Raised when this segment is reassigned to a different speaker, so the parent can rebuild <see cref="SpeakerTurnViewModel"/> grouping.</summary>
    public event EventHandler? SpeakerChanged;

    /// <summary>
    /// Re-reads <see cref="TranscriptSegment.Text"/> into <see cref="Text"/>. Called by the parent
    /// after something other than this view model wrote the segment's text — a reading-view
    /// paragraph edit distributed back over its segments, or a find/replace run.
    /// </summary>
    public void RefreshTextFromModel() => Text = Segment.Text;

    /// <summary>Called by the parent when a speaker this segment references is renamed, since <see cref="SpeakerName"/> and <see cref="SpeakerColorIndex"/> are not themselves observable state.</summary>
    public void RefreshSpeakerName()
    {
        OnPropertyChanged(nameof(SpeakerName));
        OnPropertyChanged(nameof(SpeakerColorIndex));
    }

    partial void OnTextChanged(string value)
    {
        Segment.Text = value;
        OnPropertyChanged(nameof(HasEdit));
        OnPropertyChanged(nameof(DisplayText));
    }

    partial void OnIsCurrentMatchChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(HighlightIndex));
    }

    partial void OnSpeakerIdChanged(string? value)
    {
        Segment.SpeakerId = value;
        OnPropertyChanged(nameof(SpeakerName));
        OnPropertyChanged(nameof(SpeakerColorIndex));
        SpeakerChanged?.Invoke(this, EventArgs.Empty);
    }
}
