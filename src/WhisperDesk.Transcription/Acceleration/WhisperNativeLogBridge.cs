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

        if (line.Contains("device", StringComparison.OrdinalIgnoreCase))
        {
            deviceDescription = line;
        }

        logger.LogInformation("Whisper native backend: {BackendMessage}", line);
    });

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
