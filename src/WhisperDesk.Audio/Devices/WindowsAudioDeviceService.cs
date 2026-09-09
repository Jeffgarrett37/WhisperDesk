using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Devices;

public sealed class WindowsAudioDeviceService(ILogger<WindowsAudioDeviceService> logger) : IAudioDeviceService
{
    public Task<IReadOnlyList<AudioDeviceInfo>> GetMicrophonesAsync(CancellationToken cancellationToken = default) =>
        EnumerateAsync(DataFlow.Capture, cancellationToken);

    public Task<IReadOnlyList<AudioDeviceInfo>> GetOutputDevicesAsync(CancellationToken cancellationToken = default) =>
        EnumerateAsync(DataFlow.Render, cancellationToken);

    private Task<IReadOnlyList<AudioDeviceInfo>> EnumerateAsync(DataFlow dataFlow, CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<AudioDeviceInfo>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var enumerator = new MMDeviceEnumerator();
            var results = new List<AudioDeviceInfo>();
            foreach (var device in enumerator.EnumerateAudioEndPoints(dataFlow, DeviceState.Active))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    results.Add(new AudioDeviceInfo(device.ID, device.FriendlyName));
                    logger.LogInformation("Enumerated {Flow} endpoint {DeviceName} ({DeviceId})", dataFlow, device.FriendlyName, device.ID);
                }
                finally
                {
                    device.Dispose();
                }
            }

            return results.OrderBy(device => device.FriendlyName, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }, cancellationToken);
    }
}
