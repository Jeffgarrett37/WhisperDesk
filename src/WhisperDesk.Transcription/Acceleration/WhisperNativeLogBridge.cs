using Microsoft.Extensions.Logging;
using Whisper.net.Logger;

namespace WhisperDesk.Transcription.Acceleration;

public sealed class WhisperNativeLogBridge(ILogger<WhisperNativeLogBridge> logger) : INativeLogBridge
{
    private volatile string? deviceDescription;

    // Written from a native logging callback thread; read from the transcription task thread.
    public string? DeviceDescription => deviceDescription;

    public IDisposable Attach() => LogProvider.AddLogger((_, message) =>
    {
        var line = message?.Trim() ?? string.Empty;
        if (!ShouldForward(line))
        {
            return;
        }

        // Only the first device's own line names the GPU; the "Found 1 Vulkan devices:" header and
        // other device chatter must not overwrite it.
        var deviceName = TryParseDeviceName(line);
        if (deviceName is not null)
        {
            deviceDescription = deviceName;
        }

        logger.LogInformation("Whisper native backend: {BackendMessage}", line);
    });

    /// <summary>
    /// Extracts the GPU name from the device-0 line of the native log, e.g.
    /// <c>ggml_vulkan: 0 = AMD Radeon(TM) 860M Graphics (AMD proprietary driver) | uma: 1 | ...</c> or
    /// <c>ggml_cuda_init: Device 0: NVIDIA GeForce RTX 4090, compute capability 8.9, ...</c>.
    /// Returns null for any other line.
    /// </summary>
    public static string? TryParseDeviceName(string line)
    {
        var value = line.Trim();
        string? rest = null;
        if (value.StartsWith("ggml_vulkan", StringComparison.OrdinalIgnoreCase))
        {
            const string marker = ": 0 = ";
            var at = value.IndexOf(marker, StringComparison.Ordinal);
            if (at >= 0)
            {
                rest = value[(at + marker.Length)..];
            }
        }
        else if (value.StartsWith("ggml_cuda", StringComparison.OrdinalIgnoreCase))
        {
            const string marker = "Device 0:";
            var at = value.IndexOf(marker, StringComparison.Ordinal);
            if (at >= 0)
            {
                rest = value[(at + marker.Length)..];
            }
        }

        if (rest is null)
        {
            return null;
        }

        var end = rest.IndexOfAny(['|', ',']);
        var name = (end >= 0 ? rest[..end] : rest).Trim();
        return name.Length == 0 ? null : name;
    }

    public static bool ShouldForward(string line)
    {
        var value = line.TrimStart();
        return value.StartsWith("ggml_vulkan", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("ggml_cuda", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("whisper_backend", StringComparison.OrdinalIgnoreCase) ||
            ((value.StartsWith("whisper_", StringComparison.OrdinalIgnoreCase) ||
              value.StartsWith("ggml_", StringComparison.OrdinalIgnoreCase)) &&
             value.Contains("load time", StringComparison.OrdinalIgnoreCase));
    }
}
