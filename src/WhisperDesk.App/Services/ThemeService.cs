using System.Windows;
using Microsoft.Win32;

namespace WhisperDesk.App.Services;

/// <summary>The theme actually in force, after resolving "System" against Windows.</summary>
public enum AppTheme
{
    Light,
    Dark,
}

/// <summary>
/// Pure mapping from the stored <c>ApplicationSettings.Theme</c> value to the theme to show. Kept
/// separate from <see cref="ThemeService"/> so it can be tested without a WPF application or the
/// registry.
/// </summary>
public static class ThemeResolver
{
    /// <summary>
    /// Resource path of the dictionary a theme loads from, in the same relative form App.xaml uses.
    /// Deliberately not a pack:// URI: that scheme is only registered once WPF initialises, so an
    /// absolute pack URI cannot even be constructed outside a running application, which would put
    /// this mapping beyond the reach of a headless test.
    /// </summary>
    public static Uri DictionaryUri(AppTheme theme) => new(
        theme == AppTheme.Dark ? "Themes/Dark.xaml" : "Themes/Light.xaml",
        UriKind.Relative);

    /// <summary>
    /// Resolves the stored setting. Anything that is not "Light" or "Dark" — including null, empty,
    /// a value from a newer build, and the expected "System" — follows Windows.
    /// </summary>
    public static AppTheme Resolve(string? setting, bool systemUsesLightTheme)
    {
        if (string.Equals(setting, "Light", StringComparison.OrdinalIgnoreCase))
        {
            return AppTheme.Light;
        }

        if (string.Equals(setting, "Dark", StringComparison.OrdinalIgnoreCase))
        {
            return AppTheme.Dark;
        }

        return systemUsesLightTheme ? AppTheme.Light : AppTheme.Dark;
    }
}

public interface IThemeService
{
    /// <summary>The theme currently applied.</summary>
    AppTheme Current { get; }

    /// <summary>
    /// Applies a stored theme setting ("Light", "Dark" or "System") by swapping the active theme
    /// dictionary. Safe to call repeatedly; applying the theme already in force does nothing.
    /// </summary>
    void Apply(string? setting);
}

/// <summary>
/// Swaps the merged dictionary at index 0 of the application resources, which <c>App.xaml</c>
/// reserves for the active theme. Everything downstream references theme brushes with
/// <c>DynamicResource</c>, so the swap repaints the live window.
/// </summary>
public sealed class ThemeService : IThemeService
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValue = "AppsUseLightTheme";

    private readonly Application application;
    private string currentSetting = "System";
    private bool listeningToWindows;

    public ThemeService(Application application) => this.application = application;

    public AppTheme Current { get; private set; } = AppTheme.Light;

    public void Apply(string? setting)
    {
        currentSetting = setting ?? "System";
        var follows = !string.Equals(currentSetting, "Light", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(currentSetting, "Dark", StringComparison.OrdinalIgnoreCase);

        // Only listen while the setting actually follows Windows, and only subscribe once.
        if (follows && !listeningToWindows)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            listeningToWindows = true;
        }
        else if (!follows && listeningToWindows)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            listeningToWindows = false;
        }

        ApplyResolved(ThemeResolver.Resolve(currentSetting, SystemUsesLightTheme()));
    }

    private void ApplyResolved(AppTheme theme)
    {
        var dictionaries = application.Resources.MergedDictionaries;
        if (dictionaries.Count == 0)
        {
            return;
        }

        var next = new ResourceDictionary { Source = ThemeResolver.DictionaryUri(theme) };
        dictionaries[0] = next;
        Current = theme;
    }

    /// <summary>
    /// Windows writes 1 for a light app theme and 0 for dark. A missing key means the default,
    /// which is light.
    /// </summary>
    private static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue(AppsUseLightThemeValue) is not int value || value != 0;
        }
        catch (Exception)
        {
            // A locked-down or unreadable registry must never stop the application starting.
            return true;
        }
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General)
        {
            return;
        }

        // SystemEvents raises on its own thread; resource dictionaries belong to the UI thread.
        application.Dispatcher.BeginInvoke(() => ApplyResolved(ThemeResolver.Resolve(currentSetting, SystemUsesLightTheme())));
    }
}
