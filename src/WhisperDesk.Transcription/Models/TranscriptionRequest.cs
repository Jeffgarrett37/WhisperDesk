namespace WhisperDesk.Transcription.Models;

public sealed record TranscriptionRequest(
    string RecordingId,
    string RecordingDirectory,
    string? MicrophonePath,
    string? ComputerPath,
    TimeSpan Duration,
    TranscriptionModel Model,
    string Language,
    TranscriptSource SingleTrackSource = TranscriptSource.You,
    int GpuDeviceIndex = 0,
    int ThreadCount = 0,
    bool UseFlashAttention = false,
    bool IdentifySpeakers = false,
    int ExpectedSpeakerCount = 0,
    double SpeakerMatchThreshold = TranscriptionRequest.DefaultSpeakerMatchThreshold)
{
    /// <summary>
    /// Auto-mode speaker-clustering distance threshold default. Measured against the owner's real
    /// ~30-minute two-person recording (see docs/transcription.md): none of 0.4/0.5/0.6/0.7/0.8
    /// produced the true 2 speakers, so this is the closest measured value (0.8 -> 4 speakers), not
    /// the middle of an exact-match range. Shared with <c>ApplicationSettings</c>'s default so both
    /// agree.
    /// </summary>
    public const double DefaultSpeakerMatchThreshold = 0.8;
}
