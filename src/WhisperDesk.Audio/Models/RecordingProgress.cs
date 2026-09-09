using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Models;

public sealed record RecordingProgress(
    RecordingState State,
    TimeSpan Elapsed,
    float MicrophoneLevel,
    float ComputerLevel,
    bool MicrophoneActive,
    bool ComputerActive,
    string Status,
    string? Destination);
