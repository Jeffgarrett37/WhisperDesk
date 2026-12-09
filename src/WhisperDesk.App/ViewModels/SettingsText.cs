using System.Globalization;
using WhisperDesk.Transcription.Acceleration;

namespace WhisperDesk.App.ViewModels;

/// <summary>
/// The wording around the Settings screen (mock 5): each section's title and one-line description under it,
/// the note on the left of the footer strip, and the accent chip on the Acceleration card.
/// </summary>
public static class SettingsText
{
    public static string Title(SettingsSection section) => section switch
    {
        SettingsSection.Transcription => "Transcription",
        SettingsSection.Display => "Display",
        SettingsSection.Shortcuts => "Shortcuts",
        SettingsSection.Library => "Library",
        SettingsSection.Tags => "Tags",
        SettingsSection.Voices => "Voices",
        SettingsSection.Models => "Models",
        SettingsSection.Acceleration => "Acceleration",
        SettingsSection.Updates => "Updates",
        SettingsSection.Reliability => "Reliability",
        SettingsSection.Storage => "Storage & diagnostics",
        SettingsSection.About => "About",
        _ => section.ToString(),
    };

    /// <summary>One line under the section title.</summary>
    public static string Description(SettingsSection section) => section switch
    {
        SettingsSection.Transcription => "Defaults for local transcription once a recording has finished.",
        SettingsSection.Display => "Theme, transcript view and export defaults.",
        SettingsSection.Shortcuts => "Global keyboard shortcuts that work in any application, even while WhisperDesk is hidden in the notification area.",
        SettingsSection.Library => "How the recording library is ordered.",
        SettingsSection.Tags => "Every tag in your library. Rename or delete a tag across all recordings at once.",
        SettingsSection.Voices => "Voices you asked WhisperDesk to remember, used to name matching speakers in new transcripts.",
        SettingsSection.Models => @"Downloaded on demand into %LOCALAPPDATA%\WhisperDesk\Models. Nothing is bundled and nothing downloads on its own.",
        SettingsSection.Acceleration => "Choose how Whisper uses your graphics card or processor.",
        SettingsSection.Updates => "Check GitHub for new WhisperDesk releases. No account or token is needed.",
        SettingsSection.Reliability => "Keep recordings safe if WhisperDesk or Windows stops unexpectedly.",
        SettingsSection.Storage => "Where WhisperDesk keeps recordings, models and logs on this PC.",
        SettingsSection.About => "Version, system and licence information.",
        _ => string.Empty,
    };

    /// <summary>The footer strip's left-hand note.</summary>
    public static string FooterNote(SettingsSection section) => section switch
    {
        SettingsSection.Transcription => "Each recording can override these defaults from its own sheet.",
        SettingsSection.Display => "Appearance changes apply immediately.",
        SettingsSection.Shortcuts => "Shortcut changes apply immediately. Another application can already own a combination; it then shows as unavailable.",
        SettingsSection.Library => "The sort order can also be changed from the library sidebar.",
        SettingsSection.Tags => "Renaming a tag to an existing name merges the two. Only tag names change, never audio or transcripts.",
        SettingsSection.Voices => "Voice fingerprints stay on this PC and are never logged. Renaming or deleting one never changes an existing transcript.",
        SettingsSection.Models => "Downloads are explicit and cancellable; a partial file is never used.",
        SettingsSection.Acceleration => "Transcription runs after a recording stops, never while it is being captured.",
        SettingsSection.Updates => "WhisperDesk contacts GitHub only when you check, or at startup if you turn that on. No account is needed.",
        SettingsSection.Reliability => "Audio is written to disk as it is captured, so an interrupted recording can be recovered.",
        SettingsSection.Storage => "Recordings, models and logs stay on this PC. Logs never contain audio or transcript text.",
        SettingsSection.About => "Everything runs on this PC: no account, no telemetry, no cloud transcription.",
        _ => string.Empty,
    };

    /// <summary>"Vulkan · device 0" for a GPU backend, "CPU" for the processor.</summary>
    public static string AccelerationChip(ComputeBackend active, int gpuDeviceIndex) => active switch
    {
        ComputeBackend.Cpu => "CPU",
        ComputeBackend.Cuda => string.Create(CultureInfo.InvariantCulture, $"CUDA · device {Math.Max(0, gpuDeviceIndex)}"),
        ComputeBackend.Vulkan => string.Create(CultureInfo.InvariantCulture, $"Vulkan · device {Math.Max(0, gpuDeviceIndex)}"),
        _ => "Automatic",
    };
}
