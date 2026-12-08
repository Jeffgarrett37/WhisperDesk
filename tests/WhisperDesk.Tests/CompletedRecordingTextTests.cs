using System.Globalization;
using Whisper.net.LibraryLoader;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Tests;

public sealed class CompletedRecordingTextTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static RecordingMetadata Metadata(
        bool microphone = true,
        ComputerAudioMode mode = ComputerAudioMode.None,
        string? processName = null,
        string? importedName = null) => new()
    {
        Id = "r",
        CreatedAt = new DateTimeOffset(new DateTime(2026, 11, 30, 15, 31, 0, DateTimeKind.Local)),
        Microphone = new MicrophoneMetadata { Enabled = microphone },
        ComputerAudio = new ComputerAudioMetadata { Mode = mode, ProcessName = processName },
        ImportedAudio = importedName is null
            ? null
            : new ImportedAudioMetadata { OriginalFileName = importedName, Extension = ".mp4" },
    };

    private static readonly TimeSpan FiveMinutesNine = TimeSpan.FromSeconds(309);

    [Fact]
    public void MetaLine_ComposesDateLengthSourcesAndSpeakers() =>
        Assert.Equal(
            "30 Nov 2026, 15:31 · 5m 09s · mic + Zoom Meetings · 3 speakers",
            CompletedRecordingText.MetaLine(Metadata(mode: ComputerAudioMode.Process, processName: "Zoom Meetings"), FiveMinutesNine, 3, Invariant));

    [Fact]
    public void TranscriptMetaLine_ComposesLengthSpeakersAndModel() =>
        Assert.Equal("5m 09s · 3 speakers · Small.en", CompletedRecordingText.TranscriptMetaLine(FiveMinutesNine, 3, "Small.en"));

    [Fact]
    public void TranscriptMetaLine_LeavesOutWhatIsUnknownAndSingularisesOne()
    {
        Assert.Equal("5m 09s", CompletedRecordingText.TranscriptMetaLine(FiveMinutesNine, null, null));
        Assert.Equal("5m 09s", CompletedRecordingText.TranscriptMetaLine(FiveMinutesNine, 0, " "));
        Assert.Equal("5m 09s · 1 speaker", CompletedRecordingText.TranscriptMetaLine(FiveMinutesNine, 1, null));
    }

    [Fact]
    public void MetaLine_OmitsSpeakersWithoutATranscriptAndSingularisesOne()
    {
        var metadata = Metadata(mode: ComputerAudioMode.System);

        Assert.Equal("30 Nov 2026, 15:31 · 5m 09s · mic + system audio", CompletedRecordingText.MetaLine(metadata, FiveMinutesNine, null, Invariant));
        Assert.Equal("30 Nov 2026, 15:31 · 5m 09s · mic + system audio", CompletedRecordingText.MetaLine(metadata, FiveMinutesNine, 0, Invariant));
        Assert.EndsWith("· 1 speaker", CompletedRecordingText.MetaLine(metadata, FiveMinutesNine, 1, Invariant));
    }

    [Fact]
    public void MetaLine_DescribesAnImportByItsFile() =>
        Assert.Equal(
            "30 Nov 2026, 15:31 · 5m 09s · imported board-meeting.mp4 · 2 speakers",
            CompletedRecordingText.MetaLine(Metadata(microphone: false, importedName: "board-meeting.mp4"), FiveMinutesNine, 2, Invariant));

    [Fact]
    public void SourcesLabel_CoversEveryCombination()
    {
        Assert.Equal("mic", CompletedRecordingText.SourcesLabel(Metadata()));
        Assert.Equal("system audio", CompletedRecordingText.SourcesLabel(Metadata(microphone: false, mode: ComputerAudioMode.System)));
        Assert.Equal("mic + application audio", CompletedRecordingText.SourcesLabel(Metadata(mode: ComputerAudioMode.Process)));
        Assert.Equal(string.Empty, CompletedRecordingText.SourcesLabel(Metadata(microphone: false)));
    }

    [Theory]
    [InlineData(138, 309, "02:18 / 05:09")]
    [InlineData(0, 5, "00:00 / 00:05")]
    [InlineData(138.9, 309, "02:18 / 05:09")]
    [InlineData(5, 3723, "0:00:05 / 1:02:03")]
    public void ClockPair_PadsMinutesAndAddsHoursOnlyForLongRecordings(double position, double duration, string expected) =>
        Assert.Equal(expected, CompletedRecordingText.ClockPair(TimeSpan.FromSeconds(position), TimeSpan.FromSeconds(duration)));

    private static Transcript Done(long? elapsedMs, string? backend, TranscriptStatus status = TranscriptStatus.Complete) => new()
    {
        RecordingId = "r",
        GeneratedAt = DateTimeOffset.Now,
        Language = "en",
        DurationMs = 309_000,
        Status = status,
        TranscriptionElapsedMs = elapsedMs,
        ComputeBackend = backend,
    };

    [Fact]
    public void Chip_ReportsDurationElapsedAndBackend()
    {
        var chip = TranscriptionStatusText.Chip(false, null, Done(48_000, "Vulkan"));

        Assert.Equal("Done · 5m 09s in 48s on Vulkan", chip.Text);
        Assert.Equal(RowChipKind.Success, chip.Kind);
    }

    [Fact]
    public void Chip_ForAnOlderTranscriptSimplyReadsDone()
    {
        Assert.Equal("Done · 5m 09s", TranscriptionStatusText.Chip(false, null, Done(null, null)).Text);
        Assert.Equal("Done · 5m 09s on CPU", TranscriptionStatusText.Chip(false, null, Done(null, "CPU")).Text);
        Assert.Equal("Done · 5m 09s in 12s", TranscriptionStatusText.Chip(false, null, Done(12_000, null)).Text);
    }

    [Fact]
    public void Chip_ForAPartialTranscriptIsAWarning()
    {
        var chip = TranscriptionStatusText.Chip(false, null, Done(48_000, "CUDA", TranscriptStatus.Partial));

        Assert.Equal("Partial · 5m 09s in 48s on CUDA", chip.Text);
        Assert.Equal(RowChipKind.Warning, chip.Kind);
    }

    [Fact]
    public void Chip_WhileTranscribingShowsProgressAndBeatsTheOldTranscript()
    {
        var running = TranscriptionStatusText.Chip(true, 0.62, Done(48_000, "Vulkan"));
        var unknown = TranscriptionStatusText.Chip(true, null, null);

        Assert.Equal("Transcribing 62%", running.Text);
        Assert.Equal(RowChipKind.Accent, running.Kind);
        Assert.Equal("Transcribing", unknown.Text);
    }

    [Fact]
    public void Chip_WithNoTranscriptIsNeutral()
    {
        var chip = TranscriptionStatusText.Chip(false, null, null);

        Assert.Equal("Not transcribed", chip.Text);
        Assert.Equal(RowChipKind.Neutral, chip.Kind);
    }

    [Fact]
    public void MissingModelsNote_NamesOnlyWhatIsMissing()
    {
        Assert.Equal(string.Empty, TranscriptionStatusText.MissingModelsNote(false, false));
        Assert.Contains("speaker models", TranscriptionStatusText.MissingModelsNote(true, false));
        Assert.DoesNotContain("silence", TranscriptionStatusText.MissingModelsNote(true, false));
        Assert.Contains("silence-detection", TranscriptionStatusText.MissingModelsNote(false, true));
        Assert.Contains("speaker and silence", TranscriptionStatusText.MissingModelsNote(true, true));
    }

    [Theory]
    [InlineData(RuntimeLibrary.Cuda, "CUDA")]
    [InlineData(RuntimeLibrary.Cuda12, "CUDA")]
    [InlineData(RuntimeLibrary.Vulkan, "Vulkan")]
    [InlineData(RuntimeLibrary.Cpu, "CPU")]
    [InlineData(RuntimeLibrary.CpuNoAvx, "CPU")]
    public void ComputeBackendLabel_NamesTheLoadedLibrary(RuntimeLibrary library, string expected) =>
        Assert.Equal(expected, ComputeBackendLabel.From(library));

    [Fact]
    public void ComputeBackendLabel_IsNullWhenNothingIsLoaded() =>
        Assert.Null(ComputeBackendLabel.From(null));
}

public sealed class ExportFormatLabelTests
{
    [Fact]
    public void EveryFormatHasAFriendlyLabelAndTheEnumIsUntouched()
    {
        foreach (var format in Enum.GetValues<WhisperDesk.Transcription.Models.TranscriptExportFormat>())
        {
            var label = WhisperDesk.App.Converters.ExportFormatLabelConverter.Label(format);
            Assert.NotEqual(format.ToString(), label);
            Assert.Contains("(.", label, StringComparison.Ordinal);
        }

        Assert.Equal("Subtitles (.srt)", WhisperDesk.App.Converters.ExportFormatLabelConverter.Label(WhisperDesk.Transcription.Models.TranscriptExportFormat.Srt));
    }
}
