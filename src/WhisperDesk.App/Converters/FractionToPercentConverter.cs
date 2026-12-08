using System.Globalization;
using System.Windows.Data;

namespace WhisperDesk.App.Converters;

/// <summary>Turns a 0..1 fraction into "38%" (whole percent, never a space before the sign, whatever the culture).</summary>
public sealed class FractionToPercentConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var fraction = value is double number && !double.IsNaN(number) ? number : 0.0;
        var percent = (int)Math.Round(Math.Clamp(fraction, 0.0, 1.0) * 100.0, MidpointRounding.AwayFromZero);
        return string.Create(CultureInfo.InvariantCulture, $"{percent}%");
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
