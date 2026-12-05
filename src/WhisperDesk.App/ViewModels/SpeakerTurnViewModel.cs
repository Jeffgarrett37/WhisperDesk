using CommunityToolkit.Mvvm.ComponentModel;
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
        TextEdited?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Called by the parent when a speaker this turn references is renamed, since <see cref="SpeakerName"/> and <see cref="SpeakerColorIndex"/> are not themselves observable state.</summary>
    public void RefreshSpeakerName()
    {
        OnPropertyChanged(nameof(SpeakerName));
        OnPropertyChanged(nameof(SpeakerColorIndex));
    }
}
