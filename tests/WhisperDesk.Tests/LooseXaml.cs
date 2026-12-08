namespace WhisperDesk.Tests;

/// <summary>
/// Controls.xaml refers to the app's own helper types through <c>xmlns:ctl="clr-namespace:..."</c>, which
/// is how the markup compiler needs it written (it rejects an <c>assembly=</c> naming the assembly being
/// built). Loaded loosely from disk, as some tests do, the same namespace needs the assembly named, so
/// those tests load a copy with it added.
/// </summary>
internal static class LooseXaml
{
    private static readonly object Gate = new();

    /// <summary>A file URI for a copy of <c>Themes/Controls.xaml</c> that resolves its helper types without being compiled.</summary>
    public static Uri ControlsUri()
    {
        var source = Path.Combine(RepositoryPaths.Root, "src", "WhisperDesk.App", "Themes", "Controls.xaml");
        var text = File.ReadAllText(source).Replace(
            "clr-namespace:WhisperDesk.App.Controls\"",
            "clr-namespace:WhisperDesk.App.Controls;assembly=WhisperDesk.App\"",
            StringComparison.Ordinal);

        // One file per distinct content, written once, so concurrent tests never rewrite a file another is reading.
        var name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16];
        var target = Path.Combine(Path.GetTempPath(), "whisperdesk-tests-loose-xaml", name + ".xaml");

        lock (Gate)
        {
            if (!File.Exists(target))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, text);
            }
        }

        return new Uri(target);
    }
}
