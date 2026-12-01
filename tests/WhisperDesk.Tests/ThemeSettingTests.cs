using System.Text.Json;
using WhisperDesk.App.Services;
using WhisperDesk.Core.Settings;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Tests;

/// <summary>
/// Covers the theme setting and the pure part of the theme service. The dictionary swap itself
/// needs a WPF application and is left to the manual rows in docs/manual-test-plan.md.
/// </summary>
public sealed class ThemeSettingTests
{
    [Theory]
    [InlineData("Light", true, AppTheme.Light)]
    [InlineData("Light", false, AppTheme.Light)]
    [InlineData("Dark", true, AppTheme.Dark)]
    [InlineData("Dark", false, AppTheme.Dark)]
    [InlineData("light", false, AppTheme.Light)]
    [InlineData("DARK", true, AppTheme.Dark)]
    public void AnExplicitThemeIgnoresWindows(string setting, bool systemUsesLight, AppTheme expected) =>
        Assert.Equal(expected, ThemeResolver.Resolve(setting, systemUsesLight));

    [Theory]
    [InlineData("System")]
    [InlineData("system")]
    public void OnlySystemFollowsWindows(string setting)
    {
        Assert.Equal(AppTheme.Light, ThemeResolver.Resolve(setting, systemUsesLightTheme: true));
        Assert.Equal(AppTheme.Dark, ThemeResolver.Resolve(setting, systemUsesLightTheme: false));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Sepia")]
    public void AnUnrecognisedSettingIsLightEvenWhereWindowsIsDark(string? setting)
    {
        // Light is the default, so an unreadable or future value must not drag the application
        // into dark on a machine set to dark.
        Assert.Equal(AppTheme.Light, ThemeResolver.Resolve(setting, systemUsesLightTheme: true));
        Assert.Equal(AppTheme.Light, ThemeResolver.Resolve(setting, systemUsesLightTheme: false));
    }

    [Fact]
    public void EachThemeResolvesToItsOwnDictionary()
    {
        var light = ThemeResolver.DictionaryUri(AppTheme.Light);
        var dark = ThemeResolver.DictionaryUri(AppTheme.Dark);

        Assert.NotEqual(light, dark);
        Assert.EndsWith("Themes/Light.xaml", light.ToString(), StringComparison.Ordinal);
        Assert.EndsWith("Themes/Dark.xaml", dark.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheThemeDefaultsToLight() =>
        Assert.Equal("Light", new ApplicationSettings().Theme);

    [Fact]
    public async Task TheThemeSurvivesASaveAndLoad()
    {
        using var directory = new TemporaryDirectory();
        var store = new JsonSettingsStore(new AppDataPaths(directory.Path));

        var saved = await store.LoadAsync();
        saved.Theme = "Dark";
        await store.SaveAsync(saved);

        Assert.Equal("Dark", (await store.LoadAsync()).Theme);
    }

    [Fact]
    public async Task ASettingsFileWrittenBeforeTheThemeExistedStillLoads()
    {
        using var directory = new TemporaryDirectory();
        var paths = new AppDataPaths(directory.Path);
        paths.EnsureCreated();

        // Exactly what an older build wrote: camelCase, and no theme key at all.
        var legacy = JsonSerializer.Serialize(new { transcriptionModel = "SmallEn", gpuDeviceIndex = 2 });
        await File.WriteAllTextAsync(paths.SettingsFile, legacy);

        var loaded = await new JsonSettingsStore(paths).LoadAsync();

        Assert.Equal("Light", loaded.Theme);
        Assert.Equal(2, loaded.GpuDeviceIndex);
    }
}
