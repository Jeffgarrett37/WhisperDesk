using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace WhisperDesk.App.Controls;

/// <summary>
/// A seek bar drawn as a waveform: rounded bars that fill the width, the played part in one colour and the
/// rest in another. It is a <see cref="RangeBase"/> so it binds exactly like the <c>Slider</c> it replaces
/// (Minimum, Maximum, Value two-way), and it raises <see cref="Thumb.DragStartedEvent"/> /
/// <see cref="Thumb.DragCompletedEvent"/> around a click or drag so the window's existing scrub handlers
/// (which stop the UI timer fighting the drag and seek once at the end) work unchanged.
/// </summary>
public sealed class WaveformSeekBar : RangeBase
{
    public static readonly DependencyProperty PeaksProperty = DependencyProperty.Register(
        nameof(Peaks), typeof(IReadOnlyList<float>), typeof(WaveformSeekBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PlayedBrushProperty = DependencyProperty.Register(
        nameof(PlayedBrush), typeof(Brush), typeof(WaveformSeekBar),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnplayedBrushProperty = DependencyProperty.Register(
        nameof(UnplayedBrush), typeof(Brush), typeof(WaveformSeekBar),
        new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The mock draws wide blocks: about <c>BarWidth</c> wide with <c>BarGap</c> between, stretched to fill the width exactly.</summary>
    public static readonly DependencyProperty BarWidthProperty = DependencyProperty.Register(
        nameof(BarWidth), typeof(double), typeof(WaveformSeekBar),
        new FrameworkPropertyMetadata(47.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BarGapProperty = DependencyProperty.Register(
        nameof(BarGap), typeof(double), typeof(WaveformSeekBar),
        new FrameworkPropertyMetadata(3.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Marker positions in the same unit as <see cref="RangeBase.Value"/> (seconds); each is drawn as a thin tick.</summary>
    public static readonly DependencyProperty MarkersProperty = DependencyProperty.Register(
        nameof(Markers), typeof(IReadOnlyList<double>), typeof(WaveformSeekBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MarkerBrushProperty = DependencyProperty.Register(
        nameof(MarkerBrush), typeof(Brush), typeof(WaveformSeekBar),
        new FrameworkPropertyMetadata(Brushes.Orange, FrameworkPropertyMetadataOptions.AffectsRender));

    private bool isDragging;

    static WaveformSeekBar()
    {
        FocusableProperty.OverrideMetadata(typeof(WaveformSeekBar), new FrameworkPropertyMetadata(true));
        FocusVisualStyleProperty.OverrideMetadata(typeof(WaveformSeekBar), new FrameworkPropertyMetadata(null));
        CursorProperty.OverrideMetadata(typeof(WaveformSeekBar), new FrameworkPropertyMetadata(Cursors.Hand));
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        InvalidateVisual();
    }

    protected override void OnMaximumChanged(double oldMaximum, double newMaximum)
    {
        base.OnMaximumChanged(oldMaximum, newMaximum);
        InvalidateVisual();
    }

    protected override void OnMinimumChanged(double oldMinimum, double newMinimum)
    {
        base.OnMinimumChanged(oldMinimum, newMinimum);
        InvalidateVisual();
    }

    /// <summary>Peak values, each 0..1, from the start of the recording to its end; any count (they are resampled to the bar count).</summary>
    public IReadOnlyList<float>? Peaks
    {
        get => (IReadOnlyList<float>?)GetValue(PeaksProperty);
        set => SetValue(PeaksProperty, value);
    }

    public Brush PlayedBrush
    {
        get => (Brush)GetValue(PlayedBrushProperty);
        set => SetValue(PlayedBrushProperty, value);
    }

    public Brush UnplayedBrush
    {
        get => (Brush)GetValue(UnplayedBrushProperty);
        set => SetValue(UnplayedBrushProperty, value);
    }

    public IReadOnlyList<double>? Markers
    {
        get => (IReadOnlyList<double>?)GetValue(MarkersProperty);
        set => SetValue(MarkersProperty, value);
    }

    public Brush MarkerBrush
    {
        get => (Brush)GetValue(MarkerBrushProperty);
        set => SetValue(MarkerBrushProperty, value);
    }

    public double BarWidth
    {
        get => (double)GetValue(BarWidthProperty);
        set => SetValue(BarWidthProperty, value);
    }

    public double BarGap
    {
        get => (double)GetValue(BarGapProperty);
        set => SetValue(BarGapProperty, value);
    }

    /// <summary>How many wide blocks fit across <paramref name="width"/> at the preferred bar width and gap (at least 12).</summary>
    public static int BarCountFor(double width, double barWidth, double gap)
    {
        var pitch = Math.Max(1, barWidth + gap);
        return Math.Max(12, (int)Math.Floor(width / pitch));
    }

    /// <summary>
    /// Resamples <paramref name="peaks"/> to <paramref name="barCount"/> bars (each takes the mean peak of
    /// its slice) and scales so the loudest bar is 1. Silence (or no data) yields all zeros.
    /// </summary>
    public static float[] Resample(IReadOnlyList<float>? peaks, int barCount)
    {
        var bars = new float[Math.Max(0, barCount)];
        if (peaks is null || peaks.Count == 0 || bars.Length == 0)
        {
            return bars;
        }

        var loudest = 0f;
        for (var i = 0; i < bars.Length; i++)
        {
            var from = (int)((long)i * peaks.Count / bars.Length);
            var to = Math.Max(from + 1, (int)((long)(i + 1) * peaks.Count / bars.Length));
            // The mean of the slice (not its maximum) so the few wide blocks still differ in height.
            var sum = 0f;
            var taken = 0;
            for (var j = from; j < Math.Min(to, peaks.Count); j++)
            {
                sum += peaks[j];
                taken++;
            }

            var peak = taken > 0 ? sum / taken : 0f;
            bars[i] = peak;
            loudest = Math.Max(loudest, peak);
        }

        if (loudest <= 1e-4f)
        {
            Array.Clear(bars);
            return bars;
        }

        for (var i = 0; i < bars.Length; i++)
        {
            bars[i] /= loudest;
        }

        return bars;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var gap = Math.Max(0, BarGap);
        var count = BarCountFor(width, BarWidth, gap);
        var barWidth = Math.Max(1, (width - gap * (count - 1)) / count);
        var bars = Resample(Peaks, count);
        var range = Maximum - Minimum;
        var fraction = range > 0 ? Math.Clamp((Value - Minimum) / range, 0, 1) : 0;
        const double minHeight = 4;

        // The mock shows no playhead: bars before the position are simply the played colour.
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
        for (var i = 0; i < count; i++)
        {
            var barHeight = Math.Max(minHeight, height * bars[i]);
            var x = i * (barWidth + gap);
            // A hard boundary, as the mock shows: a block is played once the position is past its start.
            var played = (double)i / count < fraction;
            drawingContext.DrawRoundedRectangle(
                played ? PlayedBrush : UnplayedBrush,
                null,
                new Rect(x, (height - barHeight) / 2, barWidth, barHeight),
                2,
                2);
        }

        // Marker ticks sit on top of the bars, full height, so a flagged moment reads at a glance.
        if (Markers is { Count: > 0 } markers && range > 0)
        {
            foreach (var position in markers)
            {
                var x = Math.Clamp((position - Minimum) / range, 0, 1) * width;
                drawingContext.DrawRectangle(MarkerBrush, null, new Rect(Math.Clamp(x - 1, 0, width - 2), 0, 2, height));
            }
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled)
        {
            return;
        }

        Focus();
        isDragging = true;
        CaptureMouse();
        RaiseEvent(new DragStartedEventArgs(0, 0));
        SetValueFromPoint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (isDragging)
        {
            SetValueFromPoint(e.GetPosition(this));
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        EndDrag(canceled: false);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndDrag(canceled: true);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = Math.Max(1, (Maximum - Minimum) / 100);
        switch (e.Key)
        {
            case Key.Left:
                Value = Math.Max(Minimum, Value - step);
                e.Handled = true;
                break;
            case Key.Right:
                Value = Math.Min(Maximum, Value + step);
                e.Handled = true;
                break;
            case Key.Home:
                Value = Minimum;
                e.Handled = true;
                break;
            case Key.End:
                Value = Maximum;
                e.Handled = true;
                break;
        }
    }

    private void SetValueFromPoint(Point point)
    {
        if (ActualWidth <= 0)
        {
            return;
        }

        var fraction = Math.Clamp(point.X / ActualWidth, 0, 1);
        Value = Minimum + fraction * (Maximum - Minimum);
    }

    private void EndDrag(bool canceled)
    {
        if (!isDragging)
        {
            return;
        }

        isDragging = false;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        RaiseEvent(new DragCompletedEventArgs(0, 0, canceled));
    }
}
