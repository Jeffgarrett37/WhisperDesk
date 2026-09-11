using System.Globalization;
using System.Windows.Data;

namespace WhisperDesk.App.Converters;

/// <summary>Negates a boolean, for binding two mutually exclusive RadioButtons to one bool property.</summary>
public sealed class BooleanNotConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool boolValue && !boolValue;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool boolValue && !boolValue;
}
