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

    /// <summary>
    /// Stage A of docs/redesign-mock-fidelity-plan.md: every style the later stages build on must exist
    /// under its documented key. A missing key is a runtime XamlParseException, not a build error.
    /// </summary>
    [Theory]
    [InlineData("Button", "PrimaryButton")]
    [InlineData("Button", "DangerOutlineButton")]
    [InlineData("Button", "CompactButton")]
    [InlineData("Button", "SettingsButton")]
    [InlineData("Button", "SmallButton")]
    [InlineData("Button", "IconButton")]
    [InlineData("Button", "IconButtonOutlined")]
    [InlineData("Button", "IconButtonSmall")]
    [InlineData("Button", "CaptionButton")]
    [InlineData("Button", "CaptionCloseButton")]
    [InlineData("Button", "ChipButton")]
    [InlineData("ContentControl", "ChipNeutral")]
    [InlineData("ContentControl", "ChipAccent")]
    [InlineData("ContentControl", "ChipSuccess")]
    [InlineData("ContentControl", "ChipWarning")]
    [InlineData("ContentControl", "ChipAmber")]
    [InlineData("ContentControl", "ChipDanger")]
    [InlineData("ContentControl", "ChipComputer")]
    [InlineData("Border", "SegmentedTrack")]
    [InlineData("Border", "SegmentedTrackCompact")]
    [InlineData("RadioButton", "SegmentedItem")]
    [InlineData("RadioButton", "SegmentedItemCompact")]
    [InlineData("CheckBox", "ToggleSwitch")]
    [InlineData("ListBoxItem", "ListRowItem")]
    [InlineData("TextBox", "SearchBox")]
    [InlineData("TextBox", "CompactTextBox")]
    [InlineData("TextBox", "SmallTextBox")]
    [InlineData("ComboBox", "CompactComboBox")]
    [InlineData("ComboBox", "SmallComboBox")]
    [InlineData("ToggleButton", "TagFilterChip")]
    [InlineData("Button", "ChipTextButton")]
    [InlineData("Button", "RowButton")]
    [InlineData("Button", "RecordButton")]
    [InlineData("Button", "StopPillButton")]
    public void StageAStylesExist(string targetType, string key)
    {
        var document = XDocument.Load(Path.Combine(RepositoryPaths.Root, ControlsPath));

        var style = Assert.Single(
            document.Root!.Elements(Presentation + "Style"),
            candidate => (string?)candidate.Attribute(Xaml + "Key") == key);
        Assert.Equal(targetType, (string?)style.Attribute("TargetType"));
    }

    /// <summary>The default control scale from the plan: 40 standard, 36 compact, 34 settings, 28 small.</summary>
    [Theory]
    [InlineData("CompactButton", "36")]
    [InlineData("SettingsButton", "34")]
    [InlineData("SmallButton", "28")]
    [InlineData("IconButton", "44")]
    [InlineData("IconButtonOutlined", "36")]
    [InlineData("CompactTextBox", "36")]
    [InlineData("CompactComboBox", "36")]
    [InlineData("SegmentedItem", "36")]
    public void ControlStylesCarryTheirPlannedHeight(string key, string minHeight)
    {
        var document = XDocument.Load(Path.Combine(RepositoryPaths.Root, ControlsPath));
        var style = Assert.Single(
            document.Root!.Elements(Presentation + "Style"),
            candidate => (string?)candidate.Attribute(Xaml + "Key") == key);

        var setter = Assert.Single(
            style.Elements(Presentation + "Setter"),
            candidate => (string?)candidate.Attribute("Property") == "MinHeight");
        Assert.Equal(minHeight, (string?)setter.Attribute("Value"));
    }

    /// <summary>
    /// WPF scales an oversized corner radius per axis, so a fixed 999 on a wide, short border draws elliptical
    /// ends. Every pill takes its radius from its own height (PillRadiusConverter) instead.
    /// </summary>
    [Fact]
    public void NoControlUsesAnOversizedCornerRadius()
    {
        var text = File.ReadAllText(Path.Combine(RepositoryPaths.Root, ControlsPath));

        Assert.DoesNotContain("CornerRadius=\"999\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Value=\"999\"", text, StringComparison.Ordinal);
        Assert.Contains("PillRadiusConverter", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultButtonIsFortyHighWithRadiusEleven()
    {
        var setters = ImplicitButtonStyle()
            .Elements(Presentation + "Setter")
            .ToDictionary(
                setter => (string?)setter.Attribute("Property") ?? string.Empty,
                setter => (string?)setter.Attribute("Value"));

        Assert.Equal("40", setters["MinHeight"]);
        Assert.Equal("11", setters["ctl:ControlChrome.CornerRadius"]);
        Assert.Equal("Medium", setters["FontWeight"]);
    }

    /// <summary>Inter ships as four static faces plus its licence, embedded as resources, never ignored by Git.</summary>
    [Fact]
    public void InterFontsAreBundledAndNotIgnored()
    {
        var fonts = Path.Combine(RepositoryPaths.Root, "src", "WhisperDesk.App", "Assets", "Fonts");
        foreach (var file in new[] { "Inter-Regular.ttf", "Inter-Medium.ttf", "Inter-SemiBold.ttf", "Inter-Bold.ttf", "Inter-OFL.txt" })
        {
            Assert.True(File.Exists(Path.Combine(fonts, file)), $"{file} is missing from Assets/Fonts.");
        }

        var project = File.ReadAllText(Path.Combine(RepositoryPaths.Root, "src", "WhisperDesk.App", "WhisperDesk.App.csproj"));
        Assert.Contains(@"<Resource Include=""Assets\Fonts\*.ttf"" />", project);
        Assert.Contains("Inter-OFL.txt", project);

        var gitignore = File.ReadAllText(Path.Combine(RepositoryPaths.Root, ".gitignore"));
        Assert.DoesNotContain("*.ttf", gitignore);
        Assert.DoesNotContain("Fonts", gitignore);
    }

    [Fact]
    public void BaseWindowFontIsInterWithSegoeFallbacks()
    {
        var text = File.ReadAllText(Path.Combine(RepositoryPaths.Root, ControlsPath));

        Assert.Contains("/WhisperDesk.App;component/Assets/Fonts/#Inter, Segoe UI Variable Text, Segoe UI", text);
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
