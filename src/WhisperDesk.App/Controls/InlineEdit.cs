using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace WhisperDesk.App.Controls;

/// <summary>
/// Keyboard and focus plumbing for an in-place editor (the completed recording's title box and the
/// "+ Add a tag" combo): it focuses the editor when it becomes visible, runs <see cref="EnterCommand"/> on
/// Enter, <see cref="EscapeCommand"/> on Esc and <see cref="LostFocusCommand"/> when focus leaves it. What
/// each does is decided by the view model's commands, so there is no business logic here.
/// </summary>
public static class InlineEdit
{
    public static readonly DependencyProperty EnterCommandProperty = DependencyProperty.RegisterAttached(
        "EnterCommand", typeof(ICommand), typeof(InlineEdit), new PropertyMetadata(null, OnCommandChanged));

    public static readonly DependencyProperty EscapeCommandProperty = DependencyProperty.RegisterAttached(
        "EscapeCommand", typeof(ICommand), typeof(InlineEdit), new PropertyMetadata(null, OnCommandChanged));

    public static readonly DependencyProperty LostFocusCommandProperty = DependencyProperty.RegisterAttached(
        "LostFocusCommand", typeof(ICommand), typeof(InlineEdit), new PropertyMetadata(null, OnCommandChanged));

    private static readonly DependencyProperty HookedProperty = DependencyProperty.RegisterAttached(
        "Hooked", typeof(bool), typeof(InlineEdit), new PropertyMetadata(false));

    public static ICommand? GetEnterCommand(DependencyObject element) => (ICommand?)element.GetValue(EnterCommandProperty);

    public static void SetEnterCommand(DependencyObject element, ICommand? value) => element.SetValue(EnterCommandProperty, value);

    public static ICommand? GetEscapeCommand(DependencyObject element) => (ICommand?)element.GetValue(EscapeCommandProperty);

    public static void SetEscapeCommand(DependencyObject element, ICommand? value) => element.SetValue(EscapeCommandProperty, value);

    public static ICommand? GetLostFocusCommand(DependencyObject element) => (ICommand?)element.GetValue(LostFocusCommandProperty);

    public static void SetLostFocusCommand(DependencyObject element, ICommand? value) => element.SetValue(LostFocusCommandProperty, value);

    private static void OnCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        _ = e;
        if (d is not UIElement element || (bool)d.GetValue(HookedProperty))
        {
            return;
        }

        d.SetValue(HookedProperty, true);
        element.PreviewKeyDown += OnPreviewKeyDown;
        element.IsKeyboardFocusWithinChanged += OnFocusWithinChanged;
        element.IsVisibleChanged += OnIsVisibleChanged;
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not DependencyObject d)
        {
            return;
        }

        // An open drop-down owns Enter (pick the item) and Esc (close the list) first.
        if (sender is ComboBox { IsDropDownOpen: true })
        {
            return;
        }

        var command = e.Key switch
        {
            Key.Enter => GetEnterCommand(d),
            Key.Escape => GetEscapeCommand(d),
            _ => null,
        };
        if (command is null)
        {
            return;
        }

        e.Handled = true;
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }

    private static void OnFocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not UIElement element || (bool)e.NewValue || !element.IsVisible)
        {
            return;
        }

        var command = GetLostFocusCommand(element);
        if (command is not null && command.CanExecute(null))
        {
            command.Execute(null);
        }
    }

    private static void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not UIElement element || !(bool)e.NewValue)
        {
            return;
        }

        // Deferred: the element is not yet laid out, and so cannot take focus, while it is becoming visible.
        element.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!element.IsVisible)
            {
                return;
            }

            element.Focus();
            if (element is TextBox box)
            {
                box.SelectAll();
            }
        });
    }
}
