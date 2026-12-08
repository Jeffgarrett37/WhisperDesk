using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace WhisperDesk.App.Controls;

/// <summary>
/// Attached properties that make a <see cref="TextBlock"/> show its <see cref="TextProperty"/> with every
/// case-insensitive occurrence of <see cref="QueryProperty"/> highlighted. The split itself is
/// <see cref="HighlightSplitter"/>.
/// <para>
/// <see cref="CurrentIndexProperty"/> is the zero-based match that is the "current" one. While it is
/// negative every match uses the strong colour (a library snippet); once it is set only that match is
/// strong and the others take the lighter colour (the transcript's find-next).
/// </para>
/// <para>
/// A <see cref="Run"/> background cannot be rounded, so the mock's 3 px highlight radius is not drawn.
/// The colours are theme resources, set by reference so a theme switch repaints them.
/// </para>
/// </summary>
public static class HighlightedText
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(HighlightedText), new PropertyMetadata(string.Empty, OnChanged));

    public static readonly DependencyProperty QueryProperty = DependencyProperty.RegisterAttached(
        "Query", typeof(string), typeof(HighlightedText), new PropertyMetadata(string.Empty, OnChanged));

    public static readonly DependencyProperty CurrentIndexProperty = DependencyProperty.RegisterAttached(
        "CurrentIndex", typeof(int), typeof(HighlightedText), new PropertyMetadata(-1, OnChanged));

    public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);

    public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);

    public static string GetQuery(DependencyObject element) => (string)element.GetValue(QueryProperty);

    public static void SetQuery(DependencyObject element, string value) => element.SetValue(QueryProperty, value);

    public static int GetCurrentIndex(DependencyObject element) => (int)element.GetValue(CurrentIndexProperty);

    public static void SetCurrentIndex(DependencyObject element, int value) => element.SetValue(CurrentIndexProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock block)
        {
            return;
        }

        var text = GetText(block) ?? string.Empty;
        var current = GetCurrentIndex(block);

        block.Inlines.Clear();
        foreach (var span in HighlightSplitter.Split(text, GetQuery(block)))
        {
            var run = new Run(text.Substring(span.Start, span.Length));
            if (span.IsMatch)
            {
                var strong = current < 0 || span.MatchIndex == current;
                run.SetResourceReference(TextElement.BackgroundProperty, strong ? "SearchHighlightBrush" : "TranscriptOtherMatchBrush");
                run.SetResourceReference(TextElement.ForegroundProperty, "SearchHighlightTextBrush");
            }

            block.Inlines.Add(run);
        }
    }
}
