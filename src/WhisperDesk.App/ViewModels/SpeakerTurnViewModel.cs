using CommunityToolkit.Mvvm.ComponentModel;
using WhisperDesk.Transcription;

namespace WhisperDesk.App.ViewModels;

/// <summary>Read-only presentation of one <see cref="SpeakerTurn"/> for the Speaker view.</summary>
public sealed partial class SpeakerTurnViewModel(
    SpeakerTurn turn,
    Func<string?, string> resolveSpeakerName,
    Func<string?, int>? resolveSpeakerColorIndex = null) : ObservableObject
{
    public SpeakerTurn Turn { get; private set; } = turn;

    public string SpeakerId => Turn.SpeakerId;

    public string SpeakerName => resolveSpeakerName(SpeakerId);

    public int SpeakerColorIndex => resolveSpeakerColorIndex?.Invoke(SpeakerId) ?? 0;

    public string Text => Turn.Text;

    public TimeSpan Start => Turn.Start;

    public string TimestampLabel => TranscriptSegmentViewModel.FormatTimestamp(Turn.Start);

    [ObservableProperty]
    private bool isMatch;

    /// <summary>Called by the parent when a speaker this turn references is renamed, since <see cref="SpeakerName"/> and <see cref="SpeakerColorIndex"/> are not themselves observable state.</summary>
    public void RefreshSpeakerName()
    {
        OnPropertyChanged(nameof(SpeakerName));
        OnPropertyChanged(nameof(SpeakerColorIndex));
    }
}
