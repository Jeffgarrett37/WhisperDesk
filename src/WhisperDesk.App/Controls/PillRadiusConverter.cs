using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace WhisperDesk.App.Controls;

/// <summary>
/// ActualHeight to a fully rounded <see cref="CornerRadius"/> (height / 2). WPF scales an oversized radius
/// per axis, so a fixed 999 on a wide, short border draws elliptical ends rather than semicircles.
/// </summary>
public sealed class PillRadiusConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        new CornerRadius(value is double height && height > 0 && !double.IsInfinity(height) ? height / 2 : 0);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
