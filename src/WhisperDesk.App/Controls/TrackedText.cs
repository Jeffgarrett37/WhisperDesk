using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Media;

namespace WhisperDesk.App.Controls;

/// <summary>
/// A single line of text drawn with letter spacing. WPF's <see cref="System.Windows.Controls.TextBlock"/>
/// has no tracking, and the design's section labels are 11 px / SemiBold / UPPERCASE / 0.08 em.
/// Each glyph is positioned individually, so kerning pairs are not applied; at this size and case that
/// is invisible. The element's accessible name is the text as given (not the upper-cased rendering).
/// </summary>
public sealed class TrackedText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(TrackedText),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnTextChanged));

    /// <summary>Letter spacing in em; the mock's .08em by default.</summary>
    public static readonly DependencyProperty TrackingProperty = DependencyProperty.Register(
        nameof(Tracking), typeof(double), typeof(TrackedText),
        new FrameworkPropertyMetadata(0.08, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(TrackedText), new FrameworkPropertyMetadata(SystemColors.ControlTextBrush, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(
        typeof(TrackedText), new FrameworkPropertyMetadata(11.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FontWeightProperty = TextElement.FontWeightProperty.AddOwner(
        typeof(TrackedText), new FrameworkPropertyMetadata(FontWeights.SemiBold, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(
        typeof(TrackedText), new FrameworkPropertyMetadata(SystemFonts.MessageFontFamily, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>The label text; it is drawn upper-cased.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public double Tracking
    {
        get => (double)GetValue(TrackingProperty);
        set => SetValue(TrackingProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public FontWeight FontWeight
    {
        get => (FontWeight)GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    public FontFamily FontFamily
    {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        AutomationProperties.SetName(d, (string?)e.NewValue ?? string.Empty);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var glyphs = Layout();
        var width = glyphs.Sum(glyph => glyph.Advance);
        var height = glyphs.Count == 0 ? 0 : glyphs.Max(glyph => glyph.Height);
        return new Size(width, height);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var x = 0.0;
        foreach (var glyph in Layout())
        {
            if (glyph.Text is not null)
            {
                drawingContext.DrawText(glyph.Text, new Point(x, 0));
            }

            x += glyph.Advance;
        }
    }

    private List<Glyph> Layout()
    {
        var result = new List<Glyph>();
        var text = Text;
        if (string.IsNullOrEmpty(text))
        {
            return result;
        }

        var typeface = new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var spacing = Tracking * FontSize;

        foreach (var character in text.ToUpper(CultureInfo.CurrentCulture))
        {
            var formatted = new FormattedText(
                character.ToString(),
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface,
                FontSize,
                Foreground,
                dpi);

            // A space has no ink, so WidthIncludingTrailingWhitespace is the only width that counts it.
            result.Add(new Glyph(character == ' ' ? null : formatted, formatted.WidthIncludingTrailingWhitespace + spacing, formatted.Height));
        }

        return result;
    }

    private readonly record struct Glyph(FormattedText? Text, double Advance, double Height);
}
