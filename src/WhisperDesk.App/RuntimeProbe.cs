using System.IO;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace WhisperDesk.App;

/// <summary>
/// Headless diagnostic entry point used by <c>scripts/publish.ps1</c> to confirm the published,
/// self-contained native Whisper runtime actually loads under the same .NET runtime the app ships.
/// It runs before any window, DI, or logging is created and always terminates the process.
/// The result is written to a file because a WinExe cannot reliably return stdout to a caller.
/// </summary>
internal static class RuntimeProbe
{
    public const string Switch = "--probe-runtime";

    public static bool ShouldRun(string[] args) => args.Contains(Switch);

    public static void RunAndExit(string[] args)
    {
        var index = Array.IndexOf(args, Switch);
        var outputPath = index >= 0 && index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal)
            ? args[index + 1]
            : Path.Combine(AppContext.BaseDirectory, "runtime-probe.txt");

        try
        {
            var runtimeInfo = WhisperFactory.GetRuntimeInfo() ?? string.Empty;
            var loadedLibrary = RuntimeOptions.LoadedLibrary?.ToString() ?? "None";
            File.WriteAllLines(outputPath,
            [
                "status=ok",
                $"runtimeInfo={runtimeInfo}",
                $"loadedLibrary={loadedLibrary}",
            ]);
            Environment.Exit(string.IsNullOrWhiteSpace(runtimeInfo) ? 2 : 0);
        }
        catch (Exception exception)
        {
            File.WriteAllLines(outputPath,
            [
                "status=error",
                $"error={exception.GetType().Name}: {exception.Message}",
            ]);
            Environment.Exit(1);
        }
    }
}
