using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WhisperDesk.Core.Models;

namespace WhisperDesk.App.ViewModels;

/// <summary>
/// One row of the Transcript tab's marker list: the time, an editable label and (via the window view
/// model's commands) seek and delete. <see cref="Label"/> is edited in place and persisted by
/// <see cref="MainWindowViewModel"/> when the box loses focus.
/// </summary>
public sealed partial class RecordingMarkerViewModel : ObservableObject
{
    public RecordingMarkerViewModel(RecordingMarker marker)
    {
        OffsetMs = marker.OffsetMs;
        label = marker.Label ?? string.Empty;
    }

    public long OffsetMs { get; }

    public string TimeText => FormatTime(OffsetMs);

    [ObservableProperty]
    private string label;

    public RecordingMarker ToMarker() =>
        new(OffsetMs, string.IsNullOrWhiteSpace(Label) ? null : Label.Trim());

    public static string FormatTime(long offsetMs)
    {
        var value = TimeSpan.FromMilliseconds(Math.Max(0, offsetMs));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{(int)value.TotalHours:00}:{value.Minutes:00}:{value.Seconds:00}");
    }
}
