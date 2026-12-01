using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace WhisperDesk.App.Converters;

/// <summary>
/// Shows an element only while an enum property equals the converter parameter. The visibility
/// counterpart of <see cref="EnumToBooleanConverter"/>, which the settings section list uses for
/// its own checked state.
/// </summary>
public sealed class EnumToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not Enum enumValue || parameter is not string parameterText)
        {
            return Visibility.Collapsed;
        }

        return string.Equals(enumValue.ToString(), parameterText, StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
