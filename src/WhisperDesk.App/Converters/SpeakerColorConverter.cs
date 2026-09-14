using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace WhisperDesk.App.Converters;

/// <summary>
/// Maps a speaker colour index (<c>SpeakerViewModel.ColorIndex</c>, or the equivalent index carried
/// by <c>SpeakerTurnViewModel.SpeakerColorIndex</c> / <c>TranscriptSegmentViewModel.SpeakerColorIndex</c>)
/// to one of a small fixed palette of frozen brushes, cycling via modulo once a session has more
/// speakers than colours.
/// </summary>
public sealed class SpeakerColorConverter : IValueConverter
{
    private static readonly SolidColorBrush[] Palette = CreatePalette();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int index ? Palette[((index % Palette.Length) + Palette.Length) % Palette.Length] : Palette[0];

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush[] CreatePalette()
    {
        string[] hex = ["#4FD1A5", "#7CB4FF", "#F3B562", "#E58BE0", "#FF8A80", "#9CD86B"];
        var brushes = new SolidColorBrush[hex.Length];
        for (var i = 0; i < hex.Length; i++)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex[i]));
            brush.Freeze();
            brushes[i] = brush;
        }

        return brushes;
    }
}
