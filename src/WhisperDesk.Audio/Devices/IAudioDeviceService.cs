using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Devices;

public interface IAudioDeviceService
{
    Task<IReadOnlyList<AudioDeviceInfo>> GetMicrophonesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AudioDeviceInfo>> GetOutputDevicesAsync(CancellationToken cancellationToken = default);
}
