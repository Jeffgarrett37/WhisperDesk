using System.Globalization;
using WhisperDesk.Audio.Monitoring;
using WhisperDesk.Core.Models;

namespace WhisperDesk.App.ViewModels;

/// <summary>When the idle input meters may run, as a pure function of what the window is showing.</summary>
public static class InputMonitorPolicy
{
    /// <summary>
    /// The meter target, or null when the monitor must be stopped: the setup view is not showing, the
    /// window is away (minimised or hidden to the tray), a recording is starting (<paramref name="suspended"/>), or nothing selectable
    /// would be metered. The microphone is metered only while <paramref name="microphoneTestActive"/> (the
    /// "Test Mic" toggle) is on, so Windows' microphone-in-use indicator is not lit all the time; the
    /// computer-audio meter is unaffected. Capture states (Preparing, Recording, Stopping) never show the setup view, so
    /// they always yield null.
    /// </summary>
    public static InputMonitorTarget? Decide(
        bool isSetupVisible,
        bool isWindowAway,
        bool suspended,
        bool microphoneTestActive,
        AudioDeviceInfo? microphone,
        ComputerAudioMode computerMode,
        AudioDeviceInfo? outputDevice,
        ProcessApplicationInfo? application)
    {
        if (!isSetupVisible || isWindowAway || suspended)
        {
            return null;
        }

        string? microphoneId = microphoneTestActive && microphone is { IsNone: false, IsAvailable: true, Id: { Length: > 0 } id } ? id : null;
        string? outputId = computerMode == ComputerAudioMode.System && outputDevice is { IsAvailable: true, Id: { Length: > 0 } output }
            ? output
            : null;
        int? processId = computerMode == ComputerAudioMode.Process ? application?.ProcessId : null;
        var effectiveMode = outputId is not null || processId is not null ? computerMode : ComputerAudioMode.None;

        return microphoneId is null && effectiveMode == ComputerAudioMode.None
            ? null
            : new InputMonitorTarget(microphoneId, effectiveMode, outputId, processId);
    }
}

/// <summary>Wording for the recorder, the sidebar live card and the sidebar status line.</summary>
public static class RecorderText
{
    /// <summary>The computer-audio chip: the mode, in the segmented control's words.</summary>
    public static string ComputerModeLabel(ComputerAudioMode mode) => mode switch
    {
        ComputerAudioMode.System => "All system audio",
        ComputerAudioMode.Process => "Specific application",
        _ => "None",
    };

    /// <summary>"Capturing · mic + Zoom Meetings": which sources the live recording is taking.</summary>
    public static string CapturingSummary(bool microphoneOn, ComputerAudioMode mode, string? applicationName, string? outputName)
    {
        var parts = new List<string>(2);
        if (microphoneOn)
        {
            parts.Add("mic");
        }

        var computer = mode switch
        {
            ComputerAudioMode.System => string.IsNullOrWhiteSpace(outputName) ? "system audio" : outputName,
            ComputerAudioMode.Process => string.IsNullOrWhiteSpace(applicationName) ? "application audio" : applicationName,
            _ => null,
        };
        if (computer is not null)
        {
            parts.Add(computer);
        }

        return parts.Count == 0 ? "Capturing" : $"Capturing · {string.Join(" + ", parts)}";
    }

    /// <summary>
    /// The live card's title: the recording folder's start time ("2026-12-01 14:06:22"), because the
    /// recording has no name yet. Falls back to "New recording" for a destination that is not a session folder.
    /// </summary>
    public static string LiveRecordingName(string? destination)
    {
        if (string.IsNullOrWhiteSpace(destination))
        {
            return "New recording";
        }

        var folder = destination.TrimEnd('\\', '/');
        var name = folder[(Math.Max(folder.LastIndexOf('\\'), folder.LastIndexOf('/')) + 1)..];
        var stamp = name.Length >= 19 ? name[..19] : name;
        return DateTime.TryParseExact(stamp, "yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var started)
            ? started.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : "New recording";
    }

    /// <summary>The coloured label over a live meter, "Microphone — Shure MV7" (the label draws upper-cased).</summary>
    public static string LiveMeterLabel(string title, string? sourceName) =>
        string.IsNullOrWhiteSpace(sourceName) ? title : $"{title} — {sourceName}";

    /// <summary>The right-hand dB readout over a live meter, "−14 dB".</summary>
    public static string DecibelReadout(float peak) =>
        $"{WhisperDesk.Audio.Capture.AudioLevel.FormatDecibels(peak)} dB";

    /// <summary>
    /// The sidebar status line: the library size, or how many recordings match the search / tag filters
    /// ("3 of 24 match “aluminum”").
    /// </summary>
    public static string LibraryStatus(int shown, int total, string? searchText, bool tagFiltersActive)
    {
        var query = searchText?.Trim() ?? string.Empty;
        var count = total.ToString(CultureInfo.InvariantCulture);
        if (query.Length > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{shown} of {count} match “{query}”");
        }

        if (tagFiltersActive)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{shown} of {count} recordings");
        }

        return total switch
        {
            0 => "No recordings yet",
            1 => "1 recording",
            _ => $"{count} recordings",
        };
    }
}
