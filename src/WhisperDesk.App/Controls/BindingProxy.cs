using System.Windows;

namespace WhisperDesk.App.Controls;

/// <summary>
/// Carries a DataContext to places XAML bindings cannot reach by tree walking, such as the items of a
/// <see cref="System.Windows.Data.CompositeCollection"/>, which are not in the visual tree.
/// </summary>
public sealed class BindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(object), typeof(BindingProxy), new PropertyMetadata(null));

    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
