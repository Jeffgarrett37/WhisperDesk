using System.Windows;
using System.Windows.Media;

namespace WhisperDesk.App.Controls;

/// <summary>
/// Attached properties that let one control template serve several styles. A template cannot take a
/// corner radius or a hover colour from the control itself (Button has neither), so the styles set
/// these and the template reads them with a <c>RelativeSource TemplatedParent</c> binding.
/// </summary>
public static class ControlChrome
{
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.RegisterAttached(
        "CornerRadius", typeof(CornerRadius), typeof(ControlChrome), new FrameworkPropertyMetadata(new CornerRadius(11)));

    /// <summary>The brush a control's chrome takes on mouse-over; set from a theme key by each style.</summary>
    public static readonly DependencyProperty HoverBackgroundProperty = DependencyProperty.RegisterAttached(
        "HoverBackground", typeof(Brush), typeof(ControlChrome), new FrameworkPropertyMetadata(null));

    /// <summary>Hint text drawn inside an empty TextBox.</summary>
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached(
        "Placeholder", typeof(string), typeof(ControlChrome), new FrameworkPropertyMetadata(string.Empty));

    /// <summary>Shows the leading magnifier glyph in a TextBox (the SearchBox style turns it on).</summary>
    public static readonly DependencyProperty ShowSearchGlyphProperty = DependencyProperty.RegisterAttached(
        "ShowSearchGlyph", typeof(bool), typeof(ControlChrome), new FrameworkPropertyMetadata(false));

    public static CornerRadius GetCornerRadius(DependencyObject element) => (CornerRadius)element.GetValue(CornerRadiusProperty);

    public static void SetCornerRadius(DependencyObject element, CornerRadius value) => element.SetValue(CornerRadiusProperty, value);

    public static Brush? GetHoverBackground(DependencyObject element) => (Brush?)element.GetValue(HoverBackgroundProperty);

    public static void SetHoverBackground(DependencyObject element, Brush? value) => element.SetValue(HoverBackgroundProperty, value);

    public static string GetPlaceholder(DependencyObject element) => (string)element.GetValue(PlaceholderProperty);

    public static void SetPlaceholder(DependencyObject element, string value) => element.SetValue(PlaceholderProperty, value);

    public static bool GetShowSearchGlyph(DependencyObject element) => (bool)element.GetValue(ShowSearchGlyphProperty);

    public static void SetShowSearchGlyph(DependencyObject element, bool value) => element.SetValue(ShowSearchGlyphProperty, value);
}
