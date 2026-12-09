using WhisperDesk.Core.Models;

namespace WhisperDesk.Core.Settings;

public sealed class ApplicationSettings
{
    public string? SelectedMicrophoneDeviceId { get; set; }

    public string? SelectedMicrophoneFriendlyName { get; set; }

    public ComputerAudioMode ComputerAudioMode { get; set; } = ComputerAudioMode.None;

    public string? SelectedOutputDeviceId { get; set; }

    public string? SelectedOutputFriendlyName { get; set; }

    public string? RememberedProcessName { get; set; }

    public string TranscriptionModel { get; set; } = "SmallEn";

    public string TranscriptionLanguage { get; set; } = "auto";

    public bool AutomaticallyTranscribeAfterRecording { get; set; }

    public RecordingSortOrder LibrarySortOrder { get; set; } = RecordingSortOrder.Newest;

    public string DefaultExportFormat { get; set; } = "Text";

    public bool RecoverInterruptedRecordingsOnStartup { get; set; } = true;

    /// <summary>Replace the WAV tracks of completed recordings older than <see cref="CompressAfterDays"/> with lossless FLAC (about half the size).</summary>
    public bool CompressOldRecordings { get; set; } = true;

    /// <summary>Age in days after which a recording is compressed (1-365; out-of-range values are clamped when used).</summary>
    public int CompressAfterDays { get; set; } = 14;

    public string ComputeBackend { get; set; } = "Auto";

    public int GpuDeviceIndex { get; set; }

    public int TranscriptionThreadCount { get; set; }

    public bool UseFlashAttention { get; set; }

    public bool IncludePrereleaseUpdates { get; set; }

    public bool CheckForUpdatesOnStartup { get; set; }

    /// <summary>Default state of the "Identify speakers" checkbox for a new transcription.</summary>
    public bool IdentifySpeakers { get; set; } = true;

    /// <summary>0 = automatic clustering; otherwise a fixed expected speaker count.</summary>
    public int ExpectedSpeakerCount { get; set; }

    /// <summary>
    /// Auto-mode speaker-clustering distance threshold (0.3-0.9; lower merges more aggressively into
    /// fewer speakers). Only applies when <see cref="ExpectedSpeakerCount"/> is 0 (Auto). Default
    /// matches <c>TranscriptionRequest.DefaultSpeakerMatchThreshold</c> (measured; see docs/transcription.md).
    /// </summary>
    public double SpeakerMatchThreshold { get; set; } = 0.8;

    /// <summary>"Speakers" or "Segments"; the default transcript view.</summary>
    public string TranscriptViewMode { get; set; } = "Speakers";

    /// <summary>Transcript reading font size in device-independent pixels (12–24).</summary>
    public double TranscriptFontSize { get; set; } = 15;

    /// <summary>Whether the transcript reading view shows a timestamp on each paragraph/segment.</summary>
    public bool ShowTranscriptTimestamps { get; set; } = true;

    /// <summary>
    /// "Light", "Dark", or "System" to follow the Windows app theme. Light is the default: it is
    /// the redesign's intended appearance, and defaulting to "System" would have started the
    /// application in dark on a machine set to dark, which is not what earlier builds did. Unknown
    /// or missing values fall back to light, so a settings file written before the theme switch
    /// existed keeps working and keeps the appearance it had.
    /// </summary>
    public string Theme { get; set; } = "Light";

    /// <summary>Global hotkey that starts or stops recording, as text such as <c>Ctrl+Alt+R</c>. An unreadable value falls back to the default.</summary>
    public string HotkeyRecordGesture { get; set; } = "Ctrl+Alt+R";

    public bool HotkeyRecordEnabled { get; set; } = true;

    /// <summary>Global hotkey that adds a marker to the recording in progress.</summary>
    public string HotkeyMarkerGesture { get; set; } = "Ctrl+Alt+M";

    public bool HotkeyMarkerEnabled { get; set; } = true;

    public double? WindowWidth { get; set; }

    public double? WindowHeight { get; set; }

    public double? WindowLeft { get; set; }

    public double? WindowTop { get; set; }

    public bool WindowMaximized { get; set; }
}
