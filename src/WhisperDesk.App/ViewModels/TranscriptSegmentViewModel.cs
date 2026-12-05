using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Globalization;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

public partial class TranscriptSegmentViewModel : ObservableObject
{
    private readonly Func<string?, string> resolveSpeakerName;
    private readonly Func<string?, int>? resolveSpeakerColorIndex;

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

    /// <summary>The parent view model's speaker list, bound to the reassignment ComboBox.</summary>
    public ObservableCollection<SpeakerViewModel> Speakers { get; }

    public string Id => Segment.Id;

    public string SourceLabel => Segment.Source.ToString();

    public string SpeakerName => resolveSpeakerName(SpeakerId);

    public int SpeakerColorIndex => resolveSpeakerColorIndex?.Invoke(SpeakerId) ?? 0;

    public static string FormatTimestamp(TimeSpan value) => value.TotalHours >= 1
        ? value.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
        : value.ToString(@"mm\:ss", CultureInfo.InvariantCulture);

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
    }

    partial void OnSpeakerIdChanged(string? value)
    {
        Segment.SpeakerId = value;
        OnPropertyChanged(nameof(SpeakerName));
        OnPropertyChanged(nameof(SpeakerColorIndex));
        SpeakerChanged?.Invoke(this, EventArgs.Empty);
    }
}
