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
    int ExpectedSpeakerCount = 0);
