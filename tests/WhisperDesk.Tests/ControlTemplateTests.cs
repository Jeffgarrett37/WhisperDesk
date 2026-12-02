using System.Xml.Linq;

namespace WhisperDesk.Tests;

/// <summary>
/// Guards the control templates against layout regressions that no automated check can see on
/// screen. WPF resolves a template at render time, so a hard-coded alignment inside one is not a
/// build error and not a startup error - it simply lays the window out wrongly, in whichever views
/// happen to use that control.
/// </summary>
public sealed class ControlTemplateTests
{
    private const string ControlsPath = "src/WhisperDesk.App/Themes/Controls.xaml";

    private static readonly XNamespace Presentation =
        "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>
    /// The implicit Button template must take its content alignment from the button rather than
    /// hard-coding Center. A Button is also the row of the recordings library, which asks for
    /// HorizontalContentAlignment="Stretch"; when the template ignored that, every row collapsed to
    /// the width of its own text, centred itself independently, and the duration column lost the
    /// space that separates it from the time.
    /// </summary>
    [Fact]
    public void ImplicitButtonTemplateHonoursContentAlignment()
    {
        var presenter = ImplicitButtonContentPresenter();

        Assert.Equal(
            "{TemplateBinding HorizontalContentAlignment}",
            (string?)presenter.Attribute("HorizontalAlignment"));
        Assert.Equal(
            "{TemplateBinding VerticalContentAlignment}",
            (string?)presenter.Attribute("VerticalAlignment"));
    }

    /// <summary>
    /// Honouring the alignment only helps if the style still centres by default: every other button
    /// in the application relies on that, and ContentPresenter's own default is Stretch.
    /// </summary>
    [Fact]
    public void ImplicitButtonStyleStillCentresContentByDefault()
    {
        var setters = ImplicitButtonStyle()
            .Elements(Presentation + "Setter")
            .ToDictionary(
                setter => (string?)setter.Attribute("Property") ?? string.Empty,
                setter => (string?)setter.Attribute("Value"));

        Assert.Equal("Center", setters.GetValueOrDefault("HorizontalContentAlignment"));
        Assert.Equal("Center", setters.GetValueOrDefault("VerticalContentAlignment"));
    }

    private static XElement ImplicitButtonContentPresenter()
    {
        var presenters = ImplicitButtonStyle()
            .Descendants(Presentation + "ContentPresenter")
            .ToArray();

        return Assert.Single(presenters);
    }

    private static XElement ImplicitButtonStyle()
    {
        var document = XDocument.Load(Path.Combine(RepositoryPaths.Root, ControlsPath));

        var styles = document
            .Root!
            .Elements(Presentation + "Style")
            .Where(style =>
                (string?)style.Attribute("TargetType") == "Button"
                && style.Attribute(Xaml + "Key") is null)
            .ToArray();

        return Assert.Single(styles);
    }
}
