using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace WhisperDesk.App.Controls;

/// <summary>
/// Makes a button open its own <see cref="ContextMenu"/> on a normal left click, anchored under the
/// button (the "Newest ▾" sort button and, later, the "Export ▾" button). A context menu otherwise opens
/// only on right-click; this is the whole of the plumbing, so the menu's items and commands stay in XAML
/// and the view model.
/// </summary>
public static class MenuOnClick
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(MenuOnClick), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ButtonBase button)
        {
            return;
        }

        button.Click -= OnClick;
        if ((bool)e.NewValue)
        {
            button.Click += OnClick;
        }
    }

    private static void OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ButtonBase { ContextMenu: { } menu } button)
        {
            return;
        }

        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.MinWidth = button.ActualWidth;
        menu.IsOpen = true;
        e.Handled = true;
    }
}
