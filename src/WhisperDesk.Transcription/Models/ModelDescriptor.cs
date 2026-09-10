namespace WhisperDesk.Transcription.Models;

public sealed record ModelDescriptor(
    TranscriptionModel Model,
    string DisplayName,
    string Description,
    string FileName,
    bool IsInstalled,
    long? FileSizeBytes,
    long ApproximateSizeBytes);
