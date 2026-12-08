using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using WhisperDesk.App.Controls;
using WhisperDesk.App.Converters;

namespace WhisperDesk.Tests;

/// <summary>The transcript toolbar's two-slot reflow panel, and the small converter that sizes paragraph line height.</summary>
public sealed class FlowBarPanelTests
{
    private static FlowBarPanel Build(double firstWidth, double firstMinimum, double secondWidth, double gap = 10)
    {
        var panel = new FlowBarPanel { Gap = gap };
        panel.Children.Add(new Border { Width = double.NaN, MinWidth = firstMinimum, Height = 36, Child = new Border { Width = firstWidth, Height = 36 } });
        panel.Children.Add(new Border { Width = secondWidth, Height = 36 });
        return panel;
    }

    private static void RunOnSta(Action action)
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

    [Fact]
    public void WideRow_PutsBothChildrenOnOneLineWithTheSecondAtTheRightEdge() => RunOnSta(() =>
    {
        var panel = Build(firstWidth: 300, firstMinimum: 200, secondWidth: 400);

        panel.Measure(new Size(900, 200));
        panel.Arrange(new Rect(0, 0, 900, panel.DesiredSize.Height));

        Assert.Equal(36, panel.DesiredSize.Height);
        Assert.Equal(0, panel.Children[0].TranslatePoint(default, panel).Y);
        Assert.Equal(500, panel.Children[1].TranslatePoint(default, panel).X);
        Assert.Equal(0, panel.Children[1].TranslatePoint(default, panel).Y);
    });

    [Fact]
    public void TightRow_ShrinksTheFirstChildDownToItsMinimumBeforeWrapping() => RunOnSta(() =>
    {
        var panel = Build(firstWidth: 400, firstMinimum: 200, secondWidth: 400);

        panel.Measure(new Size(650, 200));
        panel.Arrange(new Rect(0, 0, 650, panel.DesiredSize.Height));

        Assert.Equal(36, panel.DesiredSize.Height);
        Assert.Equal(240, panel.Children[0].RenderSize.Width);
        Assert.Equal(250, panel.Children[1].TranslatePoint(default, panel).X);
    });

    [Fact]
    public void NarrowRow_DropsTheSecondChildToItsOwnLineInsteadOfClipping() => RunOnSta(() =>
    {
        var panel = Build(firstWidth: 400, firstMinimum: 200, secondWidth: 400);

        panel.Measure(new Size(500, 200));
        panel.Arrange(new Rect(0, 0, 500, panel.DesiredSize.Height));

        Assert.Equal(36 + 10 + 36, panel.DesiredSize.Height);
        Assert.Equal(46, panel.Children[1].TranslatePoint(default, panel).Y);
        Assert.Equal(100, panel.Children[1].TranslatePoint(default, panel).X);
    });

    [Fact]
    public void ACollapsedSecondChild_LeavesNoGapAndNoSecondLine() => RunOnSta(() =>
    {
        var panel = Build(firstWidth: 400, firstMinimum: 400, secondWidth: 400);
        panel.Children[1].Visibility = Visibility.Collapsed;

        panel.Measure(new Size(450, 200));
        panel.Arrange(new Rect(0, 0, 450, panel.DesiredSize.Height));

        Assert.Equal(36, panel.DesiredSize.Height);
    });

    [Fact]
    public void ScaleConverter_MultipliesTheFontSizeIntoALineHeight()
    {
        var converter = new ScaleConverter();

        var height = (double)converter.Convert(15.5, typeof(double), "1.72", CultureInfo.InvariantCulture);

        Assert.Equal(15.5 * 1.72, height, 6);
        Assert.Equal(0, (double)converter.Convert("not a number", typeof(double), "1.72", CultureInfo.InvariantCulture));
    }
}
