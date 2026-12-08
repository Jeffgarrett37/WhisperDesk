using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WhisperDesk.IconGenerator;

/// <summary>
/// Renders the WhisperDesk application icon - the title bar's app mark (four rounded level bars,
/// two strong and two soft) in white on a rounded violet tile, matching the redesign's accent
/// (<c>AppMarkBrush</c> / <c>AccentBrush</c> #5B50D6) - at every standard Windows icon size and
/// packs the PNGs into a multi-resolution .ico. Frames up to 48 px snap every bar to whole
/// pixels so the small taskbar and title-bar sizes stay crisp.
/// Usage: <c>dotnet run -- [output.ico] [--preview dir]</c>; the preview writes each frame plus a
/// magnified sheet on light and dark grounds.
/// </summary>
internal static class Program
{
    private static readonly Color Tile = (Color)ColorConverter.ConvertFromString("#5B50D6")!;
    private static readonly Color BarStrong = Colors.White;
    private static readonly Color BarSoft = (Color)ColorConverter.ConvertFromString("#C2BCF4")!;

    private static readonly int[] Sizes = [16, 20, 24, 32, 40, 48, 64, 256];

    // The app mark in MainWindow.xaml, in its own units: the same bar heights, every bar centred
    // on one horizontal line. The bars are a little heavier than the title bar's 2.4 / 1.8 so the
    // mark holds up on a taskbar.
    private const double MarkBarWidth = 3.0;
    private const double MarkGap = 1.6;
    private static readonly double[] MarkHeights = [6, 12, 8, 3];
    private const double MarkWidth = (4 * MarkBarWidth) + (3 * MarkGap);

    /// <summary>The mark's share of the tile's width.</summary>
    private const double MarkScale = 0.60;

    [STAThread]
    private static int Main(string[] args)
    {
        string? previewDirectory = null;
        string? outputPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--preview" && i + 1 < args.Length)
            {
                previewDirectory = Path.GetFullPath(args[++i]);
            }
            else
            {
                outputPath = args[i];
            }
        }

        outputPath = Path.GetFullPath(outputPath ?? Path.Combine("..", "..", "src", "WhisperDesk.App", "Assets", "whisperdesk.ico"));
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        var bitmaps = Sizes.Select(Render).ToArray();
        WriteIco(outputPath, bitmaps.Select(EncodePng).ToArray());
        Console.WriteLine($"Wrote {outputPath} ({Sizes.Length} frames: {string.Join(", ", Sizes)} px)");

        if (previewDirectory is not null)
        {
            Directory.CreateDirectory(previewDirectory);
            for (var i = 0; i < Sizes.Length; i++)
            {
                File.WriteAllBytes(Path.Combine(previewDirectory, $"icon-{Sizes[i]}.png"), EncodePng(bitmaps[i]));
            }

            File.WriteAllBytes(Path.Combine(previewDirectory, "icon-sheet.png"), EncodePng(RenderSheet(bitmaps)));
            Console.WriteLine($"Wrote previews to {previewDirectory}");
        }

        return 0;
    }

    private static RenderTargetBitmap Render(int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            double s = size;
            var corner = s * 0.225;
            dc.DrawRoundedRectangle(new SolidColorBrush(Tile), null, new Rect(0, 0, s, s), corner, corner);

            var strong = new SolidColorBrush(BarStrong);
            var soft = new SolidColorBrush(BarSoft);
            foreach (var (bar, index) in LayoutBars(size).Select((bar, index) => (bar, index)))
            {
                var radius = bar.Width / 2;
                dc.DrawRoundedRectangle(index < 2 ? strong : soft, null, bar, radius, radius);
            }
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Places the four bars, centred in the tile; whole pixels up to 48 px.</summary>
    private static IEnumerable<Rect> LayoutBars(int size)
    {
        var unit = size * MarkScale / MarkWidth;
        if (size > 48)
        {
            var left = (size - (MarkWidth * unit)) / 2;
            for (var i = 0; i < MarkHeights.Length; i++)
            {
                var height = MarkHeights[i] * unit;
                yield return new Rect(left + (i * (MarkBarWidth + MarkGap) * unit), (size - height) / 2, MarkBarWidth * unit, height);
            }

            yield break;
        }

        var barWidth = Math.Max(2, (int)Math.Round(MarkBarWidth * unit));
        var gap = Math.Max(1, (int)Math.Round(MarkGap * unit));
        var x = (size - ((4 * barWidth) + (3 * gap))) / 2;
        foreach (var markHeight in MarkHeights)
        {
            var height = Math.Max(2, (int)Math.Round(markHeight * unit));
            if ((size - height) % 2 != 0)
            {
                height++; // keep every bar centred on the same pixel row
            }

            yield return new Rect(x, (size - height) / 2, barWidth, height);
            x += barWidth + gap;
        }
    }

    /// <summary>Every frame magnified (whole-pixel nearest neighbour) on a light row and a dark row.</summary>
    private static WriteableBitmap RenderSheet(RenderTargetBitmap[] frames)
    {
        const int cell = 288;
        var light = new byte[] { 0xF3, 0xF6, 0xF7, 0xFF };
        var dark = new byte[] { 0x19, 0x1B, 0x1C, 0xFF };
        var width = cell * frames.Length;
        var height = cell * 2;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var ground = y < cell ? light : dark;
            for (var x = 0; x < width; x++)
            {
                ground.CopyTo(pixels, ((y * width) + x) * 4);
            }
        }

        for (var i = 0; i < frames.Length; i++)
        {
            var size = frames[i].PixelWidth;
            var source = new byte[size * size * 4];
            frames[i].CopyPixels(source, size * 4, 0);
            var zoom = Math.Max(1, 256 / size);
            var offset = (cell - (size * zoom)) / 2;
            for (var row = 0; row < 2; row++)
            {
                for (var y = 0; y < size * zoom; y++)
                {
                    for (var x = 0; x < size * zoom; x++)
                    {
                        var from = (((y / zoom) * size) + (x / zoom)) * 4;
                        var to = ((((row * cell) + offset + y) * width) + (i * cell) + offset + x) * 4;
                        var alpha = source[from + 3] / 255.0;
                        for (var c = 0; c < 3; c++)
                        {
                            // Premultiplied source over an opaque ground.
                            pixels[to + c] = (byte)Math.Round(source[from + c] + (pixels[to + c] * (1 - alpha)));
                        }
                    }
                }
            }
        }

        var sheet = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        sheet.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
        return sheet;
    }

    private static byte[] EncodePng(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static void WriteIco(string path, byte[][] pngFrames)
    {
        using var file = File.Create(path);
        using var writer = new BinaryWriter(file);

        writer.Write((ushort)0);              // reserved
        writer.Write((ushort)1);              // type: icon
        writer.Write((ushort)pngFrames.Length);

        var offset = 6 + (16 * pngFrames.Length);
        for (var i = 0; i < pngFrames.Length; i++)
        {
            var dimension = Sizes[i];
            writer.Write((byte)(dimension >= 256 ? 0 : dimension)); // width  (0 => 256)
            writer.Write((byte)(dimension >= 256 ? 0 : dimension)); // height (0 => 256)
            writer.Write((byte)0);   // palette count
            writer.Write((byte)0);   // reserved
            writer.Write((ushort)1); // colour planes
            writer.Write((ushort)32); // bits per pixel
            writer.Write((uint)pngFrames[i].Length);
            writer.Write((uint)offset);
            offset += pngFrames[i].Length;
        }

        foreach (var frame in pngFrames)
        {
            writer.Write(frame);
        }
    }
}
