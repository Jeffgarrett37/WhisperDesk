using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WhisperDesk.IconGenerator;

/// <summary>
/// Renders the WhisperDesk application icon (a microphone-and-waveform glyph on the accent colour
/// over the dark ground) at 16/32/48/256 px and packs the PNGs into a multi-resolution .ico.
/// </summary>
internal static class Program
{
    private static readonly Color Ground = (Color)ColorConverter.ConvertFromString("#0B0F14")!;
    private static readonly Color Accent = (Color)ColorConverter.ConvertFromString("#4FD1A5")!;
    private static readonly Color Ink = (Color)ColorConverter.ConvertFromString("#07130F")!;

    private static readonly int[] Sizes = [16, 32, 48, 256];

    [STAThread]
    private static int Main(string[] args)
    {
        var outputPath = args.Length > 0
            ? args[0]
            : Path.Combine("..", "..", "src", "WhisperDesk.App", "Assets", "whisperdesk.ico");
        outputPath = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        var frames = Sizes.Select(RenderPng).ToArray();
        WriteIco(outputPath, frames);

        Console.WriteLine($"Wrote {outputPath} ({Sizes.Length} frames: {string.Join(", ", Sizes)} px)");
        return 0;
    }

    private static byte[] RenderPng(int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            double s = size;
            var radius = s * 0.22;
            dc.DrawRoundedRectangle(new SolidColorBrush(Ground), null, new Rect(0, 0, s, s), radius, radius);

            // Accent rounded "capsule" microphone body.
            var micWidth = s * 0.30;
            var micHeight = s * 0.44;
            var micX = (s - micWidth) / 2;
            var micY = s * 0.16;
            var micRadius = micWidth / 2;
            dc.DrawRoundedRectangle(new SolidColorBrush(Accent), null,
                new Rect(micX, micY, micWidth, micHeight), micRadius, micRadius);

            // Stand: arc cradle + stem + base, drawn in accent strokes.
            var pen = new Pen(new SolidColorBrush(Accent), Math.Max(1, s * 0.055))
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            var cradle = new StreamGeometry();
            using (var gc = cradle.Open())
            {
                var cy = s * 0.52;
                var left = s * 0.28;
                var right = s * 0.72;
                gc.BeginFigure(new Point(left, cy), isFilled: false, isClosed: false);
                gc.ArcTo(new Point(right, cy), new Size((right - left) / 2, s * 0.20),
                    0, false, SweepDirection.Clockwise, true, true);
            }

            cradle.Freeze();
            dc.DrawGeometry(null, pen, cradle);
            dc.DrawLine(pen, new Point(s / 2, s * 0.66), new Point(s / 2, s * 0.80));
            dc.DrawLine(pen, new Point(s * 0.36, s * 0.82), new Point(s * 0.64, s * 0.82));

            // Two short "sound" bars inside the mic body.
            var barBrush = new SolidColorBrush(Ink);
            var barWidth = micWidth * 0.5;
            var barX = micX + (micWidth - barWidth) / 2;
            dc.DrawRoundedRectangle(barBrush, null,
                new Rect(barX, micY + micHeight * 0.28, barWidth, Math.Max(1, s * 0.03)), s * 0.02, s * 0.02);
            dc.DrawRoundedRectangle(barBrush, null,
                new Rect(barX, micY + micHeight * 0.52, barWidth, Math.Max(1, s * 0.03)), s * 0.02, s * 0.02);
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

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
