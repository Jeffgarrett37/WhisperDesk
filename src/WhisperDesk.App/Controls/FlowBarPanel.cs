using System.Windows;
using System.Windows.Controls;

namespace WhisperDesk.App.Controls;

/// <summary>
/// Lays out exactly two children as a toolbar row that reflows instead of clipping: the first child sits
/// at the left, the second at the right of the same line, and when the line is too narrow for both the
/// second drops to its own line below (still right-aligned). Either child may itself be a
/// <see cref="WrapPanel"/>, so a cluster too wide for even a whole line wraps inside its own block.
/// <para>
/// "Too narrow" means the first child would get less than its <see cref="FrameworkElement.MinWidth"/>
/// (or, if that is zero, its width on one line) once the second child has taken what it needs. Between
/// its minimum and its natural width the first child is simply given less room, so a trimmed title
/// shrinks before anything wraps.
/// </para>
/// </summary>
public sealed class FlowBarPanel : Panel
{
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
        nameof(Gap), typeof(double), typeof(FlowBarPanel),
        new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>The space between the two children, horizontally on one line and vertically when stacked.</summary>
    public double Gap
    {
        get => (double)GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    private bool stacked;

    /// <summary>The right-hand child, or null when there is none or it is collapsed (so a hidden chip leaves no gap).</summary>
    private UIElement? SecondChild() =>
        InternalChildren.Count > 1 && InternalChildren[1].Visibility != Visibility.Collapsed ? InternalChildren[1] : null;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count == 0)
        {
            return default;
        }

        var first = InternalChildren[0];
        var second = SecondChild();
        var width = availableSize.Width;

        if (second is null)
        {
            if (InternalChildren.Count > 1)
            {
                InternalChildren[1].Measure(default);
            }

            first.Measure(availableSize);
            return first.DesiredSize;
        }

        // Natural sizes on one line.
        second.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        var secondWidth = second.DesiredSize.Width;
        first.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        var firstNatural = first.DesiredSize.Width;
        var firstMinimum = first is FrameworkElement { MinWidth: > 0 } sized ? sized.MinWidth : firstNatural;

        var firstRoom = width - secondWidth - Gap;
        if (double.IsInfinity(width) || firstRoom >= firstMinimum)
        {
            stacked = false;
            var firstWidth = double.IsInfinity(width) ? firstNatural : Math.Min(firstNatural, firstRoom);
            first.Measure(new Size(firstWidth, availableSize.Height));
            var height = Math.Max(first.DesiredSize.Height, second.DesiredSize.Height);
            return new Size(double.IsInfinity(width) ? firstWidth + Gap + secondWidth : width, height);
        }

        stacked = true;
        first.Measure(new Size(width, availableSize.Height));
        second.Measure(new Size(width, availableSize.Height));
        return new Size(width, first.DesiredSize.Height + Gap + second.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count == 0)
        {
            return finalSize;
        }

        var first = InternalChildren[0];
        var second = SecondChild();
        if (second is null)
        {
            first.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
            return finalSize;
        }

        var secondWidth = Math.Min(second.DesiredSize.Width, finalSize.Width);
        if (!stacked)
        {
            var line = Math.Max(first.DesiredSize.Height, second.DesiredSize.Height);
            var firstWidth = Math.Min(first.DesiredSize.Width, Math.Max(0, finalSize.Width - secondWidth - Gap));
            first.Arrange(new Rect(0, (line - first.DesiredSize.Height) / 2, firstWidth, first.DesiredSize.Height));
            second.Arrange(new Rect(finalSize.Width - secondWidth, (line - second.DesiredSize.Height) / 2, secondWidth, second.DesiredSize.Height));
            return finalSize;
        }

        first.Arrange(new Rect(0, 0, finalSize.Width, first.DesiredSize.Height));
        second.Arrange(new Rect(finalSize.Width - secondWidth, first.DesiredSize.Height + Gap, secondWidth, second.DesiredSize.Height));
        return finalSize;
    }
}
