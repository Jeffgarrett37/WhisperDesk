namespace WhisperDesk.App.Services;

/// <summary>Pure parsing of WhisperDesk's command-line switches.</summary>
public static class CommandLine
{
    public const string QuitSwitch = "--quit";

    /// <summary>
    /// True when the arguments contain <c>--quit</c> (case-insensitive), which asks a running
    /// instance to exit. No other spelling, such as <c>/quit</c>, is accepted.
    /// </summary>
    public static bool IsQuit(IEnumerable<string>? args) =>
        args is not null && args.Any(argument => string.Equals(argument, QuitSwitch, StringComparison.OrdinalIgnoreCase));
}
