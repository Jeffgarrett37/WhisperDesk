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

    // Role.Console is the default endpoint ordinary applications record from; Role.Communications is only
    // the separate "default communication device" some systems configure. Console matches what the
    // Windows Sound settings call the default input device.
    public Task<string?> GetDefaultMicrophoneIdAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<string?>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console))
                {
                    return null;
                }

                using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
                return device.ID;
            }
            catch (System.Runtime.InteropServices.COMException exception)
            {
                logger.LogWarning(exception, "The default capture endpoint could not be read");
                return null;
            }
        }, cancellationToken);
    }

    // PKEY_Device_ContainerId: the same value on a headset's capture and render endpoints.
    private static readonly PropertyKey ContainerIdKey = new(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);

    // Windows gives every non-removable endpoint (the built-in microphone array and speakers) this
    // placeholder rather than a real container id, so it says nothing about two endpoints belonging together.
    private static readonly Guid BuiltInContainerId = new("00000000-0000-0000-ffff-ffffffffffff");

    private static string? TryReadContainerId(MMDevice device)
    {
        try
        {
            return device.Properties.TryGetValue<Guid>(ContainerIdKey, out var id) && id != Guid.Empty && id != BuiltInContainerId
                ? id.ToString("D")
                : null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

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
                    results.Add(new AudioDeviceInfo(device.ID, device.FriendlyName, ContainerId: TryReadContainerId(device)));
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
