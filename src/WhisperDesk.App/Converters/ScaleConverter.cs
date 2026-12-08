using System.Globalization;
using System.Windows.Data;

namespace WhisperDesk.App.Converters;

/// <summary>
/// <c>value × parameter</c>. The transcript paragraph's line height is its font size times 1.72, and
/// <c>TextBlock.LineHeight</c> is an absolute length, so the font-size buttons need it recomputed.
/// </summary>
public sealed class ScaleConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var size = value is double number && !double.IsNaN(number) ? number : 0.0;
        var factor = parameter switch
        {
            double d => d,
            string text when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 1.0,
        };

        return size * factor;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
