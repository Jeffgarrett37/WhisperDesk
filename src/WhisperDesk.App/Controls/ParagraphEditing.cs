using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace WhisperDesk.App.Controls;

/// <summary>
/// Plumbing for a transcript row that swaps a read-only paragraph for its text box (click, or Enter/F2 on
/// the selected row). When the text box becomes visible it takes keyboard focus with the caret at the end,
/// and when keyboard focus leaves it <see cref="EndCommand"/> runs so the view model swaps the row back.
/// Whether the row is being edited, and what ending it means, are view-model state; this only turns
/// focus into commands.
/// <para>
/// The end command is deferred to the dispatcher's Background priority. The text box commits its binding
/// on <c>LostFocus</c>, which is raised after the focus-within change; ending the edit synchronously could
/// collapse the box before that commit ran.
/// </para>
/// </summary>
public static class ParagraphEditing
{
    public static readonly DependencyProperty EndCommandProperty = DependencyProperty.RegisterAttached(
        "EndCommand", typeof(ICommand), typeof(ParagraphEditing), new PropertyMetadata(null, OnEndCommandChanged));

    public static ICommand? GetEndCommand(DependencyObject element) => (ICommand?)element.GetValue(EndCommandProperty);

    public static void SetEndCommand(DependencyObject element, ICommand? value) => element.SetValue(EndCommandProperty, value);

    private static void OnEndCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
        {
            return;
        }

        element.IsKeyboardFocusWithinChanged -= OnFocusWithinChanged;
        element.IsVisibleChanged -= OnIsVisibleChanged;
        if (e.NewValue is not null)
        {
            element.IsKeyboardFocusWithinChanged += OnFocusWithinChanged;
            element.IsVisibleChanged += OnIsVisibleChanged;
        }
    }

    private static void OnFocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not UIElement element || (bool)e.NewValue || !element.IsVisible)
        {
            return;
        }

        var command = GetEndCommand(element);
        if (command is null)
        {
            return;
        }

        element.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            // Focus may have come straight back (a click inside the box); only end when it is really gone.
            if (!element.IsKeyboardFocusWithin && command.CanExecute(null))
            {
                command.Execute(null);
            }
        });
    }

    private static void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not UIElement element || !(bool)e.NewValue)
        {
            return;
        }

        // Deferred: the box is not yet laid out, and so cannot take focus, while it is becoming visible.
        element.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!element.IsVisible)
            {
                return;
            }

            element.Focus();
            if (element is TextBox box)
            {
                box.CaretIndex = box.Text.Length;
            }
        });
    }
}
