namespace WhisperDesk.Transcription.Models;

public sealed record TranscriptionRequest(
    string RecordingId,
    string RecordingDirectory,
    string? MicrophonePath,
    string? ComputerPath,
    TimeSpan Duration,
    TranscriptionModel Model,
    string Language,
    TranscriptSource SingleTrackSource = TranscriptSource.You);
