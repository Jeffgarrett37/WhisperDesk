using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Devices;

public interface IAudioDeviceService
{
    Task<IReadOnlyList<AudioDeviceInfo>> GetMicrophonesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AudioDeviceInfo>> GetOutputDevicesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The id of the Windows default capture endpoint (the "Console" role: the one Windows itself
    /// records from by default), or null when there is none or it cannot be read.
    /// </summary>
    Task<string?> GetDefaultMicrophoneIdAsync(CancellationToken cancellationToken = default);
}
