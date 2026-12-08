using NAudio.Wave;
using NAudio.CoreAudioApi;
using WhisperDesk.Audio.Capture;

namespace WhisperDesk.Audio.Monitoring;

/// <summary>Opens a process-loopback endpoint (one application's audio), so the monitor is testable without Windows audio.</summary>
public interface IProcessLoopbackFactory
{
    Task<CaptureEndpoint> OpenAsync(int processId, CancellationToken cancellationToken = default);
}

/// <summary>
/// The production factory. The builder chain is the one <c>RecordingService</c> uses for a recording
/// (include the target's process tree, the 48 kHz float working format, 100 ms buffer, MMCSS "Audio").
/// </summary>
public sealed class WasapiProcessLoopbackFactory : IProcessLoopbackFactory
{
    public async Task<CaptureEndpoint> OpenAsync(int processId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            throw new PlatformNotSupportedException("Specific-application audio requires Windows 10 build 19041 or later.");
        }

        var recorder = await new WasapiRecorderBuilder()
            .WithProcessLoopback((uint)processId, ProcessLoopbackMode.IncludeTargetProcessTree)
            .WithFormat(RealtimeSourceWriter.WorkingFormat)
            .WithBufferLength(100)
            .WithMmcssThreadPriority("Audio")
            .BuildAsync();
        return new CaptureEndpoint(new WasapiCaptureRecorder(recorder), null);
    }
}
