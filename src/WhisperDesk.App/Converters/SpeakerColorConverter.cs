using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace WhisperDesk.App.Converters;

/// <summary>
/// Maps a speaker colour index (<c>SpeakerViewModel.ColorIndex</c>, or the equivalent index carried
/// by <c>SpeakerTurnViewModel.SpeakerColorIndex</c> / <c>TranscriptSegmentViewModel.SpeakerColorIndex</c>)
/// to one of a small fixed palette, cycling via modulo once a session has more speakers than
/// colours.
/// </summary>
/// <remarks>
/// <para>
/// The colours themselves live in the theme dictionaries as <c>SpeakerBrush0</c>…<c>SpeakerBrush5</c>
/// (see <c>Themes/Light.xaml</c>), because a speaker name is drawn as foreground text and the dark
/// theme's pastels are unreadable on a light ground.
/// </para>
/// <para>
/// A converter returns a brush once per binding evaluation, so a resolved brush does <em>not</em>
/// follow a live theme switch on its own; the theme service added in stage 5 of
/// docs/redesign-theme-plan.md must re-raise the speaker colour notifications. When no
/// <see cref="Application"/> exists — unit tests — or a key is missing, the original dark palette
/// is used as a frozen fallback so the converter never throws.
/// </para>
/// </remarks>
public sealed class SpeakerColorConverter : IValueConverter
{
    /// <summary>Number of distinct speaker colours each theme dictionary must define.</summary>
    public const int PaletteCount = 6;

    private static readonly SolidColorBrush[] FallbackPalette = CreateFallbackPalette();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var index = value is int requested
            ? ((requested % PaletteCount) + PaletteCount) % PaletteCount
            : 0;

        // ConverterParameter "Dot" selects the saturated dot palette (SpeakerDotBrush0-5) the side panel's
        // cards use; without it the result is the darker text palette used for speaker names.
        return string.Equals(parameter as string, "Dot", StringComparison.Ordinal)
            ? Application.Current?.TryFindResource(string.Create(CultureInfo.InvariantCulture, $"SpeakerDotBrush{index}")) as Brush ?? FallbackPalette[index]
            : Resolve(index);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static Brush Resolve(int index) =>
        Application.Current?.TryFindResource(ResourceKey(index)) as Brush ?? FallbackPalette[index];

    /// <summary>Theme-dictionary key holding the colour for <paramref name="index"/>.</summary>
    public static string ResourceKey(int index) =>
        string.Create(CultureInfo.InvariantCulture, $"SpeakerBrush{index}");

    private static SolidColorBrush[] CreateFallbackPalette()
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
