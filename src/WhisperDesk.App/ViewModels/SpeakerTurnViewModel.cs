using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WhisperDesk.Transcription;

namespace WhisperDesk.App.ViewModels;

/// <summary>
/// Presentation of one <see cref="SpeakerTurn"/> for the Speaker (reading) view. <see cref="Text"/>
/// is editable: the view binds it with <c>UpdateSourceTrigger=LostFocus</c> so a paragraph edit is
/// committed once, and <see cref="TextEdited"/> lets the parent write it back over the turn's
/// segments through <see cref="TranscriptTextEditing.ApplyTurnEdit"/>.
/// </summary>
public sealed partial class SpeakerTurnViewModel(
    SpeakerTurn turn,
    Func<string?, string> resolveSpeakerName,
    Func<string?, int>? resolveSpeakerColorIndex = null) : ObservableObject
{
    public SpeakerTurn Turn { get; private set; } = turn;

    public string SpeakerId => Turn.SpeakerId;

    public string SpeakerName => resolveSpeakerName(SpeakerId);

    public int SpeakerColorIndex => resolveSpeakerColorIndex?.Invoke(SpeakerId) ?? 0;

    /// <summary>
    /// The paragraph's text, editable in place. Setting it does not itself change the transcript;
    /// the parent view model handles <see cref="TextEdited"/> and distributes the new text back
    /// over <see cref="SpeakerTurn.Segments"/>.
    /// </summary>
    [ObservableProperty]
    private string text = turn.Text;

    /// <summary>Raised when <see cref="Text"/> is changed (from the reading view, on focus loss).</summary>
    public event EventHandler? TextEdited;

    /// <summary>
    /// The paragraph as Whisper first wrote it: the segments' <c>OriginalText</c> joined the same way
    /// <see cref="SpeakerTurn.Text"/> joins <c>Text</c>. Never edited.
    /// </summary>
    public string OriginalText { get; } = string.Join(
        ' ',
        turn.Segments.Select(segment => segment.OriginalText.Trim()).Where(text => text.Length > 0));

    /// <summary>The "view original" mode is on: <see cref="DisplayText"/> is <see cref="OriginalText"/> and the row cannot be edited.</summary>
    public bool IsShowingOriginal { get; private set; }

    /// <summary>What the read-only paragraph shows: the edited <see cref="Text"/>, or <see cref="OriginalText"/> while viewing the original.</summary>
    public string DisplayText => IsShowingOriginal ? OriginalText : Text;

    public bool CanEdit => !IsShowingOriginal;

    /// <summary>The paragraph is swapped for its text box (a click, or Enter/F2 on the selected row). Focus loss ends it.</summary>
    [ObservableProperty]
    private bool isEditing;

    /// <summary>
    /// Which match inside <see cref="DisplayText"/> is the transcript's current search match, or
    /// <see cref="TranscriptSegmentViewModel.NoCurrentMatch"/> when this paragraph does not hold it.
    /// </summary>
    [ObservableProperty]
    private int highlightIndex = TranscriptSegmentViewModel.NoCurrentMatch;

    /// <summary>Opens the paragraph for editing. Not available while the original text is shown.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void BeginEdit() => IsEditing = true;

    /// <summary>Closes the editor, keeping whatever was typed (the text box commits on focus loss).</summary>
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

    public TimeSpan Start => Turn.Start;

    public string TimestampLabel => TranscriptSegmentViewModel.FormatTimestamp(Turn.Start);

    [ObservableProperty]
    private bool isMatch;

    /// <summary>True for the paragraph that contains the current playback position (set by <see cref="TranscriptionViewModel"/> only when the playing row changes, never per tick).</summary>
    [ObservableProperty]
    private bool isPlaying;

    partial void OnTextChanged(string value)
    {
        _ = value;
        OnPropertyChanged(nameof(DisplayText));
        TextEdited?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Called by the parent when a speaker this turn references is renamed, since <see cref="SpeakerName"/> and <see cref="SpeakerColorIndex"/> are not themselves observable state.</summary>
    public void RefreshSpeakerName()
    {
        OnPropertyChanged(nameof(SpeakerName));
        OnPropertyChanged(nameof(SpeakerColorIndex));
    }
}
