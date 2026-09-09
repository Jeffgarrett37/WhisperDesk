using CommunityToolkit.Mvvm.ComponentModel;
using System.Globalization;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

public partial class TranscriptSegmentViewModel : ObservableObject
{
    [ObservableProperty]
    private string text;

    [ObservableProperty]
    private bool isMatch;

    [ObservableProperty]
    private bool isCurrentMatch;

    public TranscriptSegmentViewModel(TranscriptSegment segment)
    {
        Segment = segment;
        text = segment.Text;
    }

    public TranscriptSegment Segment { get; }

    public string Id => Segment.Id;

    public string SourceLabel => Segment.Source.ToString();

    public string TimestampLabel => Segment.Start.TotalHours >= 1
        ? Segment.Start.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
        : Segment.Start.ToString(@"mm\:ss", CultureInfo.InvariantCulture);

    public bool HasEdit => !string.Equals(Text.Trim(), Segment.OriginalText, StringComparison.Ordinal);

    partial void OnTextChanged(string value)
    {
        Segment.Text = value;
        OnPropertyChanged(nameof(HasEdit));
    }
}
