using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// What a re-identification run needs: the existing transcript and the one source track to diarize
/// again (the computer track, or the imported audio). The microphone is never a valid source.
/// </summary>
public sealed record SpeakerReidentificationRequest(
    Transcript Transcript,
    string RecordingDirectory,
    string AudioPath,
    TranscriptSource Source,
    int ExpectedSpeakerCount,
    double MatchThreshold,
    int ThreadCount);

/// <summary>
/// Re-runs speaker identification (and only that) on an existing transcript. Never runs Whisper and
/// never changes a segment's text, original text or timing.
/// </summary>
public interface ISpeakerReidentifier
{
    /// <summary>
    /// Returns a new transcript in which only the <c>SpeakerId</c> of the requested source's segments
    /// (and the speaker list) differ; the input transcript is not modified, so a cancel or failure leaves
    /// it exactly as it was. Progress is a 0..1 fraction of the diarization.
    /// </summary>
    Task<Transcript> ReidentifyAsync(
        SpeakerReidentificationRequest request,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}
