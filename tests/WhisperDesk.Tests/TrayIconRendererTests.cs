using System.Drawing;
using WhisperDesk.App.Services;

namespace WhisperDesk.Tests;

/// <summary>
/// Renders the tray glyph headlessly. They depend on no particular icon font: with neither Segoe icon
/// font installed the renderer draws its own capsule-and-stand, and the assertions hold either way.
/// </summary>
public sealed class TrayIconRendererTests
{
    private static readonly bool[] BothModes = [true, false];

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void Render_ProducesAnIconOfTheRequestedSize_ForBothTaskbarModes(int size)
    {
        OnStaThread(() =>
        {
            foreach (var light in BothModes)
            {
                using var icon = TrayIconRenderer.Render(size, light);
                Assert.Equal(size, icon.Width);
                Assert.Equal(size, icon.Height);
            }
        });
    }

    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    public void Render_DrawsOpaqueInk_AndLeavesTheCornersTransparent(int size)
    {
        OnStaThread(() =>
        {
            foreach (var light in BothModes)
            {
                using var icon = TrayIconRenderer.Render(size, light);
                using var bitmap = icon.ToBitmap();

                Assert.Equal(0, bitmap.GetPixel(0, 0).A);
                Assert.Equal(0, bitmap.GetPixel(size - 1, 0).A);
                Assert.Equal(0, bitmap.GetPixel(0, size - 1).A);
                Assert.Equal(0, bitmap.GetPixel(size - 1, size - 1).A);
                Assert.Contains(Pixels(bitmap, size), pixel => pixel.A > 200);
            }
        });
    }

    [Fact]
    public void Render_UsesDarkInkOnALightTaskbar_AndLightInkOnADarkOne()
    {
        OnStaThread(() =>
        {
            using (var onLight = TrayIconRenderer.Render(32, lightTaskbar: true))
            using (var bitmap = onLight.ToBitmap())
            {
                var ink = Pixels(bitmap, 32).Where(pixel => pixel.A > 200).ToList();
                Assert.NotEmpty(ink);
                Assert.All(ink, pixel => Assert.True(pixel.R < 100 && pixel.G < 100 && pixel.B < 100, $"ink {pixel} is not dark"));
            }

            using (var onDark = TrayIconRenderer.Render(32, lightTaskbar: false))
            using (var bitmap = onDark.ToBitmap())
            {
                var ink = Pixels(bitmap, 32).Where(pixel => pixel.A > 200).ToList();
                Assert.NotEmpty(ink);
                Assert.All(ink, pixel => Assert.True(pixel.R > 155 && pixel.G > 155 && pixel.B > 155, $"ink {pixel} is not light"));
            }
        });
    }

    private static IEnumerable<Color> Pixels(Bitmap bitmap, int size)
    {
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                yield return bitmap.GetPixel(x, y);
            }
        }
    }

    private static void OnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
