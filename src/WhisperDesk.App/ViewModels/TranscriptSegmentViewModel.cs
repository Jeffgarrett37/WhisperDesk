using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Globalization;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

public partial class TranscriptSegmentViewModel : ObservableObject
{
    private readonly Func<string?, string> resolveSpeakerName;

    [ObservableProperty]
    private string text;

    [ObservableProperty]
    private string? speakerId;

    [ObservableProperty]
    private bool isMatch;

    [ObservableProperty]
    private bool isCurrentMatch;

    public TranscriptSegmentViewModel(
        TranscriptSegment segment,
        Func<string?, string> resolveSpeakerName,
        ObservableCollection<SpeakerViewModel> speakers)
    {
        Segment = segment;
        text = segment.Text;
        speakerId = segment.SpeakerId;
        this.resolveSpeakerName = resolveSpeakerName;
        Speakers = speakers;
    }

    public TranscriptSegment Segment { get; }

    /// <summary>The parent view model's speaker list, bound to the reassignment ComboBox.</summary>
    public ObservableCollection<SpeakerViewModel> Speakers { get; }

    public string Id => Segment.Id;

    public string SourceLabel => Segment.Source.ToString();

    public string SpeakerName => resolveSpeakerName(SpeakerId);

    public static string FormatTimestamp(TimeSpan value) => value.TotalHours >= 1
        ? value.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
        : value.ToString(@"mm\:ss", CultureInfo.InvariantCulture);

    public string TimestampLabel => FormatTimestamp(Segment.Start);

    public bool HasEdit => !string.Equals(Text, Segment.OriginalText, StringComparison.Ordinal);

    /// <summary>Raised when this segment is reassigned to a different speaker, so the parent can rebuild <see cref="SpeakerTurnViewModel"/> grouping.</summary>
    public event EventHandler? SpeakerChanged;

    /// <summary>Called by the parent when a speaker this segment references is renamed, since <see cref="SpeakerName"/> is not itself observable state.</summary>
    public void RefreshSpeakerName() => OnPropertyChanged(nameof(SpeakerName));

    partial void OnTextChanged(string value)
    {
        Segment.Text = value;
        OnPropertyChanged(nameof(HasEdit));
    }

    partial void OnSpeakerIdChanged(string? value)
    {
        Segment.SpeakerId = value;
        OnPropertyChanged(nameof(SpeakerName));
        SpeakerChanged?.Invoke(this, EventArgs.Empty);
    }
}
