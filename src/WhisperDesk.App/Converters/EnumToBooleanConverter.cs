using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace WhisperDesk.App.Converters;

public sealed class EnumToBooleanConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not Enum enumValue || parameter is not string parameterText)
        {
            return false;
        }

        return string.Equals(enumValue.ToString(), parameterText, StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is true && parameter is string parameterText)
        {
            return Enum.Parse(targetType, parameterText, ignoreCase: true);
        }

        return DependencyProperty.UnsetValue;
    }
}
