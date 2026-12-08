using System.Globalization;
using System.IO;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

/// <summary>Wording for the completed-recording sheet's header and player.</summary>
public static class CompletedRecordingText
{
    /// <summary>
    /// "30 Nov 2026, 15:31 · 5m 09s · mic + Zoom Meetings · 3 speakers". The sources come from the
    /// recording's metadata, an imported file is "imported &lt;file&gt;", and the speaker count appears only
    /// when a transcript with identified speakers exists.
    /// </summary>
    public static string MetaLine(RecordingMetadata metadata, TimeSpan duration, int? speakerCount, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        culture ??= CultureInfo.CurrentCulture;
        var parts = new List<string>(4)
        {
            metadata.CreatedAt.LocalDateTime.ToString("d MMM yyyy, HH:mm", culture),
            RecordingListItemViewModel.FormatDurationWords(duration),
        };

        var sources = SourcesLabel(metadata);
        if (sources.Length > 0)
        {
            parts.Add(sources);
        }

        if (speakerCount is > 0)
        {
            parts.Add(speakerCount == 1 ? "1 speaker" : string.Create(CultureInfo.InvariantCulture, $"{speakerCount} speakers"));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>
    /// The transcript toolbar's line under the title: "5m 09s · 3 speakers · Small.en". The speaker count
    /// and the model name are left out when unknown.
    /// </summary>
    public static string TranscriptMetaLine(TimeSpan duration, int? speakerCount, string? modelName)
    {
        var parts = new List<string>(3) { RecordingListItemViewModel.FormatDurationWords(duration) };
        if (speakerCount is > 0)
        {
            parts.Add(speakerCount == 1 ? "1 speaker" : string.Create(CultureInfo.InvariantCulture, $"{speakerCount} speakers"));
        }

        if (!string.IsNullOrWhiteSpace(modelName))
        {
            parts.Add(modelName);
        }

        return string.Join(" · ", parts);
    }

    /// <summary>"mic + Zoom Meetings", "mic", "system audio", or "imported board-meeting.mp4".</summary>
    public static string SourcesLabel(RecordingMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (metadata.ImportedAudio is { } imported)
        {
            return $"imported {imported.OriginalFileName}";
        }

        var sources = new List<string>(2);
        if (metadata.Microphone.Enabled)
        {
            sources.Add("mic");
        }

        var computer = metadata.ComputerAudio.Mode switch
        {
            ComputerAudioMode.System => "system audio",
            ComputerAudioMode.Process => ApplicationName(metadata.ComputerAudio) ?? "application audio",
            _ => null,
        };
        if (computer is not null)
        {
            sources.Add(computer);
        }

        return string.Join(" + ", sources);
    }

    private static string? ApplicationName(ComputerAudioMetadata computer)
    {
        if (!string.IsNullOrWhiteSpace(computer.ProcessName))
        {
            return computer.ProcessName;
        }

        return string.IsNullOrWhiteSpace(computer.ExecutablePath)
            ? null
            : Path.GetFileNameWithoutExtension(computer.ExecutablePath);
    }

    /// <summary>"02:18 / 05:09" (hours appear only for a recording of an hour or more).</summary>
    public static string ClockPair(TimeSpan position, TimeSpan duration)
    {
        var longForm = duration.TotalHours >= 1;
        return $"{Clock(position, longForm)} / {Clock(duration, longForm)}";
    }

    private static string Clock(TimeSpan value, bool longForm)
    {
        var total = (long)Math.Max(0, Math.Floor(value.TotalSeconds));
        return longForm
            ? string.Create(CultureInfo.InvariantCulture, $"{total / 3600}:{total % 3600 / 60:00}:{total % 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{total / 60:00}:{total % 60:00}");
    }
}

/// <summary>Wording and chip kinds for the completed-recording sheet's Local transcription card.</summary>
public static class TranscriptionStatusText
{
    /// <summary>
    /// The card's status chip. Transcribing (with the live percentage when known) beats everything;
    /// then "Done · 5m 09s in 48s on Vulkan" for a complete transcript (a partial one is a warning);
    /// otherwise "Not transcribed". The "in 48s" and "on Vulkan" parts appear only when the transcript
    /// recorded them, so a transcript from before they existed reads "Done · 5m 09s".
    /// </summary>
    public static RowChip Chip(bool isTranscribing, double? fraction, Transcript? transcript)
    {
        if (isTranscribing)
        {
            return fraction is { } value
                ? new RowChip(
                    string.Create(CultureInfo.InvariantCulture, $"Transcribing {(int)Math.Round(Math.Clamp(value, 0.0, 1.0) * 100)}%"),
                    RowChipKind.Accent)
                : new RowChip("Transcribing", RowChipKind.Accent);
        }

        if (transcript is null)
        {
            return new RowChip("Not transcribed", RowChipKind.Neutral);
        }

        var text = (transcript.Status == TranscriptStatus.Complete ? "Done" : "Partial")
            + " · " + RecordingListItemViewModel.FormatDurationWords(TimeSpan.FromMilliseconds(transcript.DurationMs));
        if (transcript.TranscriptionElapsedMs is { } elapsed and > 0)
        {
            text += " in " + RecordingListItemViewModel.FormatDurationWords(TimeSpan.FromMilliseconds(elapsed));
        }

        if (!string.IsNullOrWhiteSpace(transcript.ComputeBackend))
        {
            text += " on " + transcript.ComputeBackend;
        }

        return new RowChip(text, transcript.Status == TranscriptStatus.Complete ? RowChipKind.Success : RowChipKind.Warning);
    }

    /// <summary>The single muted line about optional models the next run would want; empty when nothing is missing.</summary>
    public static string MissingModelsNote(bool speakerModelsMissing, bool silenceModelMissing) =>
        (speakerModelsMissing, silenceModelMissing) switch
        {
            (true, true) => "The speaker and silence-detection models are not installed, so speakers are not told apart and silence is transcribed too.",
            (true, false) => "The speaker models are not installed, so speakers will not be told apart.",
            (false, true) => "The silence-detection model is not installed, so silent stretches are transcribed too.",
            _ => string.Empty,
        };
}
