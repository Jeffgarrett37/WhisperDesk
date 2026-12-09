using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Speakers;
using WhisperDesk.Transcription.Speech;

namespace WhisperDesk.Transcription;

/// <summary>
/// Everything one transcription run needs apart from the recording itself: the model and language and
/// the engine tuning and speaker options the user has chosen. It is a plain value so a run does not
/// depend on which recording (if any) the UI has open.
/// </summary>
public sealed record TranscriptionJobOptions(
    TranscriptionModel Model,
    string Language,
    int GpuDeviceIndex = 0,
    int ThreadCount = 0,
    bool UseFlashAttention = false,
    bool IdentifySpeakers = false,
    int ExpectedSpeakerCount = 0,
    double SpeakerMatchThreshold = TranscriptionRequest.DefaultSpeakerMatchThreshold);

/// <summary>
/// The saved transcript, plus what the run could not do because an optional model was not installed
/// (the caller words the note; speaker identification and silence skipping are skipped, never faked).
/// </summary>
public sealed record TranscriptionJobResult(Transcript Transcript, bool SpeakerModelsMissing, bool SpeechModelMissing);

/// <summary>
/// Runs one recording through the local transcription pipeline (Whisper, silence gating, speaker
/// identification, hallucination cleanup) and persists the result. It holds no per-recording state, so
/// the open-recording transcription and the batch queue share exactly the same pipeline.
/// </summary>
public interface ITranscriptionJobRunner
{
    /// <summary>
    /// Transcribes <paramref name="recording"/> and saves the transcript to its folder. When the run is
    /// cancelled nothing is saved, so any transcript already stored is preserved.
    /// </summary>
    Task<TranscriptionJobResult> RunAsync(
        RecordingCatalogItem recording,
        TranscriptionJobOptions options,
        IProgress<TranscriptionProgress>? progress,
        CancellationToken cancellationToken);
}

public sealed class TranscriptionJobRunner(
    ITranscriptionEngine transcriptionEngine,
    ITranscriptRepository transcriptRepository,
    ISpeakerModelManager speakerModelManager,
    ISpeechModelManager speechModelManager) : ITranscriptionJobRunner
{
    public async Task<TranscriptionJobResult> RunAsync(
        RecordingCatalogItem recording,
        TranscriptionJobOptions options,
        IProgress<TranscriptionProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(options);

        var metadata = recording.Metadata;
        var isImported = metadata.ImportedAudio is not null;
        var microphonePath = isImported ? recording.MixPath : ResolveSourcePath(recording.DirectoryPath, metadata.Microphone.File);
        var computerPath = !isImported
            ? ResolveSourcePath(recording.DirectoryPath, metadata.ComputerAudio.File)
            : null;

        // A request for exactly one speaker skips diarization entirely, so it needs no speaker models.
        var speakerModelsMissing = options.IdentifySpeakers
            && !SingleSpeakerAssignment.Applies(options.ExpectedSpeakerCount)
            && !speakerModelManager.IsInstalled;
        var speechModelMissing = !speechModelManager.IsInstalled;
        var request = new TranscriptionRequest(
            metadata.Id,
            recording.DirectoryPath,
            microphonePath,
            computerPath,
            recording.Duration,
            options.Model,
            options.Language,
            isImported ? TranscriptSource.Imported : TranscriptSource.You,
            options.GpuDeviceIndex,
            options.ThreadCount,
            options.UseFlashAttention,
            options.IdentifySpeakers && !speakerModelsMissing,
            options.ExpectedSpeakerCount,
            options.SpeakerMatchThreshold);

        var generated = await transcriptionEngine.TranscribeAsync(request, progress, cancellationToken).ConfigureAwait(false);
        await transcriptRepository.SaveAsync(recording.DirectoryPath, generated, cancellationToken).ConfigureAwait(false);
        return new TranscriptionJobResult(generated, speakerModelsMissing, speechModelMissing);
    }

    private static string? ResolveSourcePath(string directory, string? fileName) =>
        string.IsNullOrWhiteSpace(fileName) ? null : Path.Combine(directory, fileName);
}
