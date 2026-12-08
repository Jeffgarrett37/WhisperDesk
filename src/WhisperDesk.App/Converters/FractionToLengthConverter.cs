using System.Globalization;
using System.Windows.Data;

namespace WhisperDesk.App.Converters;

/// <summary>
/// Turns a 0..1 fraction into a length: <c>fraction × parameter</c> (the full length, in device-independent
/// pixels). The level-history bars use it so the view model stays free of pixel sizes.
/// </summary>
public sealed class FractionToLengthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var fraction = value is double number ? number : 0.0;
        var full = parameter switch
        {
            double d => d,
            string text when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 1.0,
        };

        return Math.Round(Math.Clamp(fraction, 0.0, 1.0) * full, 1);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
