using System.Text.RegularExpressions;
using System.Xml.Linq;
using WhisperDesk.App.Converters;

namespace WhisperDesk.Tests;

/// <summary>
/// Guards the invariants the two theme dictionaries depend on (docs/redesign-theme-plan.md).
/// These are deliberately text-level checks over the XAML sources: a key missing from one theme is
/// a runtime failure that only appears when a user switches themes and lands on the one screen
/// that uses it, which no automated UI coverage in this repository would catch.
/// </summary>
public sealed class ThemeDictionaryTests
{
    private const string ThemesDirectory = "src/WhisperDesk.App/Themes";

    private static readonly string[] ColourConsumingFiles =
    [
        "src/WhisperDesk.App/App.xaml",
        "src/WhisperDesk.App/Themes/Controls.xaml",
        "src/WhisperDesk.App/Views/MainWindow.xaml",
    ];

    [Fact]
    public void LightAndDarkDefineTheSameKeys()
    {
        var light = BrushKeys("Light.xaml");
        var dark = BrushKeys("Dark.xaml");

        Assert.Equal(light.OrderBy(key => key, StringComparer.Ordinal), dark.OrderBy(key => key, StringComparer.Ordinal));
        Assert.NotEmpty(light);
    }

    [Fact]
    public void BothThemesDefineEverySpeakerColour()
    {
        var light = BrushKeys("Light.xaml");
        var dark = BrushKeys("Dark.xaml");

        for (var index = 0; index < SpeakerColorConverter.PaletteCount; index++)
        {
            var key = SpeakerColorConverter.ResourceKey(index);
            Assert.Contains(key, light);
            Assert.Contains(key, dark);
        }
    }

    [Fact]
    public void NoLiteralColoursOutsideTheThemeDictionaries()
    {
        foreach (var relativePath in ColourConsumingFiles)
        {
            var text = File.ReadAllText(Path.Combine(RepositoryPaths.Root, relativePath));
            var literals = Regex.Matches(text, "#[0-9A-Fa-f]{6}\\b").Select(match => match.Value).ToArray();

            Assert.True(
                literals.Length == 0,
                $"'{relativePath}' must take every colour from a theme key, but contains: {string.Join(", ", literals)}");
        }
    }

    [Fact]
    public void BrushesAreReferencedDynamicallySoAThemeSwitchReachesThem()
    {
        foreach (var relativePath in ColourConsumingFiles)
        {
            var text = File.ReadAllText(Path.Combine(RepositoryPaths.Root, relativePath));
            var staticBrushReferences = Regex
                .Matches(text, "\\{StaticResource [A-Za-z]*Brush\\}")
                .Select(match => match.Value)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            Assert.True(
                staticBrushReferences.Length == 0,
                $"'{relativePath}' must use DynamicResource for theme brushes, because a StaticResource " +
                $"resolves once at load and will not follow a theme switch. Found: {string.Join(", ", staticBrushReferences)}");
        }
    }

    [Fact]
    public void EveryReferencedBrushKeyExists()
    {
        var defined = BrushKeys("Light.xaml");

        foreach (var relativePath in ColourConsumingFiles)
        {
            var text = File.ReadAllText(Path.Combine(RepositoryPaths.Root, relativePath));
            var referenced = Regex
                .Matches(text, "\\{DynamicResource ([A-Za-z0-9]+)\\}")
                .Select(match => match.Groups[1].Value)
                .Distinct(StringComparer.Ordinal);

            foreach (var key in referenced)
            {
                Assert.True(
                    defined.Contains(key),
                    $"'{relativePath}' references '{key}', which no theme dictionary defines.");
            }
        }
    }

    /// <summary>
    /// Stage A of docs/redesign-mock-fidelity-plan.md: the mock's design tokens are all present, by role,
    /// in both themes (the parity test above proves both; this proves none was dropped).
    /// </summary>
    [Theory]
    [InlineData("ControlBorderBrush")]
    [InlineData("InnerCardBorderBrush")]
    [InlineData("IconHoverBrush")]
    [InlineData("PrimaryButtonBrush")]
    [InlineData("PrimaryButtonHoverBrush")]
    [InlineData("DangerOutlineBorderBrush")]
    [InlineData("SegmentedTrackBrush")]
    [InlineData("SegmentedSelectedBrush")]
    [InlineData("ListRowSelectedBrush")]
    [InlineData("ChipNeutralBrush")]
    [InlineData("ChipAccentBrush")]
    [InlineData("ChipSuccessBrush")]
    [InlineData("ChipWarningBrush")]
    [InlineData("ChipAmberBrush")]
    [InlineData("ChipDangerBrush")]
    [InlineData("ChipComputerBrush")]
    [InlineData("LiveRecordingBorderBrush")]
    [InlineData("LiveRecordingFillBrush")]
    [InlineData("TranscriptToolbarBrush")]
    [InlineData("TurnHoverBrush")]
    [InlineData("EditFocusRingBrush")]
    [InlineData("MeterMicBrush")]
    [InlineData("MeterMicRecentBrush")]
    [InlineData("MeterComputerBrush")]
    [InlineData("MeterComputerRecentBrush")]
    [InlineData("WaveformPlayedBrush")]
    [InlineData("WaveformUnplayedBrush")]
    [InlineData("ToggleOnBrush")]
    [InlineData("ToggleOffBrush")]
    [InlineData("ToggleKnobBrush")]
    [InlineData("TransportPlayBrush")]
    [InlineData("RecordButtonBrush")]
    [InlineData("AppMarkBrush")]
    [InlineData("SpeakerDotBrush0")]
    [InlineData("RaisedShadowColor")]
    [InlineData("RecordShadowColor")]
    public void StageATokenIsDefinedInBothThemes(string key)
    {
        Assert.Contains(key, BrushKeys("Light.xaml"));
        Assert.Contains(key, BrushKeys("Dark.xaml"));
    }

    /// <summary>
    /// A misspelled style key is the same class of failure as a missing brush: XAML compiles, and
    /// the window throws a <c>XamlParseException</c> the first time that element is realised - which,
    /// inside a DataTemplate, can be the first time a transcript is opened rather than at startup.
    /// </summary>
    [Fact]
    public void EveryReferencedStyleKeyExists()
    {
        var defined = KeyedResourceNames();

        foreach (var relativePath in ColourConsumingFiles)
        {
            var text = File.ReadAllText(Path.Combine(RepositoryPaths.Root, relativePath));
            var referenced = Regex
                .Matches(text, "\\{StaticResource ([A-Za-z0-9]+)\\}")
                .Select(match => match.Groups[1].Value)
                .Distinct(StringComparer.Ordinal);

            foreach (var key in referenced)
            {
                Assert.True(
                    defined.Contains(key),
                    $"'{relativePath}' references the resource '{key}', which nothing defines.");
            }
        }
    }

    /// <summary>Every x:Key defined anywhere in the application's XAML, converters included.</summary>
    private static HashSet<string> KeyedResourceNames()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        return ColourConsumingFiles
            .Select(relativePath => XDocument.Load(Path.Combine(RepositoryPaths.Root, relativePath)))
            .SelectMany(document => document.Descendants())
            .Select(element => element.Attribute(x + "Key")?.Value)
            .Where(key => !string.IsNullOrEmpty(key))
            .Select(key => key!)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static HashSet<string> BrushKeys(string fileName)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var document = XDocument.Load(Path.Combine(RepositoryPaths.Root, ThemesDirectory, fileName));

        return document
            .Root!
            .Elements()
            .Select(element => element.Attribute(x + "Key")?.Value)
            .Where(key => !string.IsNullOrEmpty(key))
            .Select(key => key!)
            .ToHashSet(StringComparer.Ordinal);
    }
}
