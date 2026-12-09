using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WhisperDesk.App.Controls;

/// <summary>
/// Runs <see cref="CommandProperty"/> with <see cref="CommandParameterProperty"/> when an always-visible
/// editor (a marker label box) loses keyboard focus or Enter is pressed. Unlike <see cref="InlineEdit"/> it
/// never grabs focus when it becomes visible. What the command does is the view model's business.
/// </summary>
public static class CommitOnBlur
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command", typeof(ICommand), typeof(CommitOnBlur), new PropertyMetadata(null, OnCommandChanged));

    public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.RegisterAttached(
        "CommandParameter", typeof(object), typeof(CommitOnBlur), new PropertyMetadata(null));

    private static readonly DependencyProperty HookedProperty = DependencyProperty.RegisterAttached(
        "Hooked", typeof(bool), typeof(CommitOnBlur), new PropertyMetadata(false));

    public static ICommand? GetCommand(DependencyObject element) => (ICommand?)element.GetValue(CommandProperty);

    public static void SetCommand(DependencyObject element, ICommand? value) => element.SetValue(CommandProperty, value);

    public static object? GetCommandParameter(DependencyObject element) => element.GetValue(CommandParameterProperty);

    public static void SetCommandParameter(DependencyObject element, object? value) => element.SetValue(CommandParameterProperty, value);

    private static void OnCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        _ = e;
        if (d is not UIElement element || (bool)d.GetValue(HookedProperty))
        {
            return;
        }

        d.SetValue(HookedProperty, true);
        element.PreviewKeyDown += OnPreviewKeyDown;
        element.LostKeyboardFocus += OnLostKeyboardFocus;
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox box)
        {
            return;
        }

        // Pushes the typed text to the binding first, then runs the commit.
        box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        Run(box);
        e.Handled = true;
    }

    private static void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox box && !box.IsKeyboardFocusWithin)
        {
            // LostFocus binding updates run before this commit is observed by the command.
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            Run(box);
        }
    }

    private static void Run(DependencyObject element)
    {
        var command = GetCommand(element);
        var parameter = GetCommandParameter(element);
        if (command is not null && command.CanExecute(parameter))
        {
            command.Execute(parameter);
        }
    }
}
