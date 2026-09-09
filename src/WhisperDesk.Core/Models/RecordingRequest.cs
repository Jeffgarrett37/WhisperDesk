namespace WhisperDesk.Core.Models;

public sealed record RecordingRequest(
    AudioDeviceInfo Microphone,
    ComputerAudioMode ComputerAudioMode,
    AudioDeviceInfo? OutputDevice,
    ProcessApplicationInfo? Process)
{
    public bool IsMicrophoneEnabled => !Microphone.IsNone && Microphone.IsAvailable && Microphone.Id is not null;

    public bool IsComputerAudioEnabled => ComputerAudioMode != ComputerAudioMode.None;

    public void Validate()
    {
        if (!IsMicrophoneEnabled && !IsComputerAudioEnabled)
        {
            throw new InvalidOperationException("Select a microphone or a computer-audio source before recording.");
        }

        if (ComputerAudioMode == ComputerAudioMode.System &&
            (OutputDevice is null || !OutputDevice.IsAvailable || OutputDevice.Id is null))
        {
            throw new InvalidOperationException("Select an available output device for all-system audio.");
        }

        if (ComputerAudioMode == ComputerAudioMode.Process && Process is null)
        {
            throw new InvalidOperationException("Select a running application for process audio.");
        }
    }
}
