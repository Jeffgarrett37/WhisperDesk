using System.Globalization;
using System.Windows.Data;

namespace WhisperDesk.App.Converters;

/// <summary>
/// Two-way equality between a string property and the converter parameter, for radio buttons bound
/// to a setting that is stored as text rather than an enum (the theme setting, which is persisted
/// as "Light", "Dark" or "System" so that an unknown future value stays readable).
/// </summary>
public sealed class StringEqualsToBooleanConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string text
        && parameter is string parameterText
        && string.Equals(text, parameterText, StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        // Only the button being checked writes back; the ones being unchecked must leave the
        // property alone, or the last one to clear would win.
        value is true && parameter is string parameterText ? parameterText : Binding.DoNothing;
}
