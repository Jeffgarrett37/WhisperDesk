using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace WhisperDesk.App.Services;

/// <summary>
/// Draws the notification-area microphone glyph. Nothing here is a committed binary: the glyph comes from
/// the Segoe icon font when Windows has one, and otherwise from a small drawn capsule-and-stand.
/// </summary>
public static class TrayIconRenderer
{
    private const string MicrophoneGlyph = "\uE720";
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string SystemUsesLightThemeValue = "SystemUsesLightTheme";
    private const double GlyphFill = 0.8;

    private static readonly string[] IconFonts = ["Segoe Fluent Icons", "Segoe MDL2 Assets"];

    /// <summary>
    /// Whether the taskbar (and so the notification area) is light. This is <c>SystemUsesLightTheme</c>,
    /// not the <c>AppsUseLightTheme</c> value the app theme reads; a missing or unreadable value is dark.
    /// </summary>
    public static bool SystemUsesLightTaskbar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue(SystemUsesLightThemeValue) is int value && value == 1;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Renders a square, transparent-background microphone icon of <paramref name="sizePx"/> pixels.</summary>
    public static System.Drawing.Icon Render(int sizePx, bool lightTaskbar)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sizePx, 8);
        var brush = new SolidColorBrush(lightTaskbar ? Color.FromRgb(0x1F, 0x1F, 0x1F) : Colors.White);
        brush.Freeze();

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            DrawGlyph(context, sizePx, brush);
        }

        var target = new RenderTargetBitmap(sizePx, sizePx, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var stride = sizePx * 4;
        var pixels = new byte[stride * sizePx];
        target.CopyPixels(pixels, stride, 0);
        return ToIcon(pixels, sizePx);
    }

    private static void DrawGlyph(DrawingContext context, int size, Brush brush)
    {
        if (FindIconFont() is { } family)
        {
            var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var text = new FormattedText(
                MicrophoneGlyph,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                size,
                brush,
                1.0);
            var geometry = text.BuildGeometry(new Point(0, 0));
            var bounds = geometry.Bounds;
            if (!bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0)
            {
                // Fit by the real ink bounds, not the font's line box, so the glyph is centred and about
                // 80 % of the square whichever icon font supplied it.
                var scale = size * GlyphFill / Math.Max(bounds.Width, bounds.Height);
                var matrix = Matrix.Identity;
                matrix.Translate(-(bounds.X + (bounds.Width / 2)), -(bounds.Y + (bounds.Height / 2)));
                matrix.Scale(scale, scale);
                matrix.Translate(size / 2d, size / 2d);
                context.PushTransform(new MatrixTransform(matrix));
                context.DrawGeometry(brush, null, geometry);
                context.Pop();
                return;
            }
        }

        DrawFallback(context, size, brush);
    }

    /// <summary>A capsule, a cradle arc, a stem and a base, drawn in a 16 x 16 space.</summary>
    private static void DrawFallback(DrawingContext context, int size, Brush brush)
    {
        var scale = size * GlyphFill / 16d;
        var offset = (size - (16 * scale)) / 2;
        context.PushTransform(new MatrixTransform(scale, 0, 0, scale, offset, offset));
        var pen = new Pen(brush, 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        context.DrawRoundedRectangle(brush, null, new Rect(5.5, 0.8, 5, 9), 2.5, 2.5);
        var cradle = new PathGeometry(
        [
            new PathFigure(
                new Point(3.2, 7),
                [new ArcSegment(new Point(12.8, 7), new Size(4.8, 4.8), 0, false, SweepDirection.Counterclockwise, true)],
                false),
        ]);
        context.DrawGeometry(null, pen, cradle);
        context.DrawLine(pen, new Point(8, 11.8), new Point(8, 15));
        context.DrawLine(pen, new Point(5.5, 15), new Point(10.5, 15));
        context.Pop();
    }

    private static FontFamily? FindIconFont()
    {
        var installed = Fonts.SystemFontFamilies;
        foreach (var name in IconFonts)
        {
            foreach (var family in installed)
            {
                if (string.Equals(family.Source, name, StringComparison.OrdinalIgnoreCase))
                {
                    return family;
                }
            }
        }

        return null;
    }

    private static System.Drawing.Icon ToIcon(byte[] premultipliedBgra, int size)
    {
        // WPF renders premultiplied alpha; GDI+ wants straight alpha for a plain 32bpp ARGB bitmap.
        var straight = new byte[premultipliedBgra.Length];
        for (var index = 0; index < premultipliedBgra.Length; index += 4)
        {
            var alpha = premultipliedBgra[index + 3];
            straight[index + 3] = alpha;
            if (alpha == 0)
            {
                continue;
            }

            for (var channel = 0; channel < 3; channel++)
            {
                straight[index + channel] = (byte)Math.Min(255, (premultipliedBgra[index + channel] * 255 + (alpha / 2)) / alpha);
            }
        }

        using var bitmap = new System.Drawing.Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(
            new System.Drawing.Rectangle(0, 0, size, size),
            System.Drawing.Imaging.ImageLockMode.WriteOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            for (var row = 0; row < size; row++)
            {
                Marshal.Copy(straight, row * size * 4, data.Scan0 + (row * data.Stride), size * 4);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var borrowed = System.Drawing.Icon.FromHandle(handle);

            // FromHandle does not own the handle; the clone owns its own copy, so the original can be
            // destroyed now and no GDI handle leaks on each re-render.
            return (System.Drawing.Icon)borrowed.Clone();
        }
        finally
        {
            _ = DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);
}
