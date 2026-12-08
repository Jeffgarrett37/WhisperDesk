using System.Globalization;
using System.Windows.Data;

namespace WhisperDesk.App.Converters;

/// <summary>
/// <c>value − parameter</c>, never below zero. Lets a title cap its own width to the room its container
/// leaves after a neighbouring button, so a long name trims instead of pushing the button out.
/// </summary>
public sealed class WidthMinusConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var width = value is double number && !double.IsNaN(number) ? number : 0.0;
        var minus = parameter switch
        {
            double d => d,
            string text when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0.0,
        };

        return Math.Max(0, width - minus);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
