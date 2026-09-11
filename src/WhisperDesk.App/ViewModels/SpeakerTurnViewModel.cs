using CommunityToolkit.Mvvm.ComponentModel;
using WhisperDesk.Transcription;

namespace WhisperDesk.App.ViewModels;

/// <summary>Read-only presentation of one <see cref="SpeakerTurn"/> for the Speaker view.</summary>
public sealed partial class SpeakerTurnViewModel(SpeakerTurn turn) : ObservableObject
{
    public SpeakerTurn Turn { get; private set; } = turn;

    public string SpeakerId => Turn.SpeakerId;

    public string SpeakerName => Turn.SpeakerName;

    public string Text => Turn.Text;

    public TimeSpan Start => Turn.Start;

    public string TimestampLabel => TranscriptSegmentViewModel.FormatTimestamp(Turn.Start);

    [ObservableProperty]
    private bool isMatch;
}
