namespace WhisperDesk.Transcription.Acceleration;

public interface INativeLogBridge
{
    string? DeviceDescription { get; }

    IDisposable Attach();
}
