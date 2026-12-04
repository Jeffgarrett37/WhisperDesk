using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using WhisperDesk.Audio.Models;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Audio.Capture;

internal sealed class CaptureSession(
    RecordingPaths paths,
    RecordingRequest request,
    RecordingMetadata metadata,
    IReadOnlyList<CaptureSource> sources,
    ILogger logger,
    Action<string, Exception?> reportIssue) : IDisposable
{
    private readonly CancellationTokenSource sessionCancellation = new();
    private readonly ConcurrentQueue<string> issues = new();
    private Task? pumpTask;
    private Task? processMonitorTask;
    private int stopping;

    public RecordingPaths Paths { get; } = paths;

    public RecordingRequest Request { get; } = request;

    public RecordingMetadata Metadata { get; } = metadata;

    public IReadOnlyList<CaptureSource> Sources { get; } = sources;

    public Stopwatch Clock { get; } = new();

    public bool IsStopping => Volatile.Read(ref stopping) != 0;

    public float MicrophoneLevel => Sources.FirstOrDefault(source => source.Kind == RecordingSourceKind.Microphone)?.Writer.Level ?? 0f;

    public float ComputerLevel => Sources.FirstOrDefault(source => source.Kind == RecordingSourceKind.ComputerAudio)?.Writer.Level ?? 0f;

    public bool MicrophoneActive => Sources.Any(source => source.Kind == RecordingSourceKind.Microphone && source.Started);

    public bool ComputerActive => Sources.Any(source => source.Kind == RecordingSourceKind.ComputerAudio && source.Started);

    public void AddIssue(string message) => issues.Enqueue(message);

    public SourceDeviceStatus? GetDeviceStatus(RecordingSourceKind kind)
    {
        var source = Sources.FirstOrDefault(candidate => candidate.Kind == kind);
        return source is null
            ? null
            : new SourceDeviceStatus(source.DeviceId, source.FriendlyName, source.SupportsSwitching, source.Disconnected);
    }

    /// <summary>
    /// Rebinds one source to another endpoint mid-recording and records the change in the metadata,
    /// the log and the session issues. The source's WAV file and the shared clock are untouched.
    /// </summary>
    public async Task<CaptureSwitchResult> SwitchSourceAsync(
        RecordingSourceKind kind,
        AudioDeviceInfo device,
        string reason,
        CancellationToken cancellationToken)
    {
        var source = Sources.FirstOrDefault(candidate => candidate.Kind == kind);
        if (source is null)
        {
            return new CaptureSwitchResult(SwitchOutcome.NotSupported, "That source is not part of this recording.");
        }

        if (IsStopping)
        {
            return new CaptureSwitchResult(SwitchOutcome.Abandoned);
        }

        var result = await source.SwitchToAsync(device.Id!, device.FriendlyName, cancellationToken);
        if (result.Outcome == SwitchOutcome.Switched)
        {
            var offset = Clock.Elapsed;
            RecordDeviceChange(source, device.Id, device.FriendlyName, offset, reason);
            logger.LogInformation(
                "{SourceName} switched to {DeviceName} ({DeviceId}) at {OffsetSeconds:F1}s; capture format {CaptureFormat}; reason {Reason}",
                source.Name,
                device.FriendlyName,
                device.Id,
                offset.TotalSeconds,
                source.Recorder.WaveFormat,
                reason);
            AddIssue($"{source.Name} switched to {device.FriendlyName} at {FormatOffset(offset)} ({reason}).");
        }
        else if (result.Outcome is SwitchOutcome.OpenFailed or SwitchOutcome.StartFailed)
        {
            reportIssue($"{source.Name} could not switch to {device.FriendlyName}: {result.Error}", null);
        }

        return result;
    }

    public void RecordDeviceChange(CaptureSource source, string? deviceId, string? friendlyName, TimeSpan offset, string reason)
    {
        lock (Metadata.DeviceChanges)
        {
            Metadata.DeviceChanges.Add(new DeviceChangeMetadata(
                DeviceChangeSources.FromKind(source.Kind),
                (long)Math.Round(offset.TotalMilliseconds),
                deviceId,
                friendlyName,
                reason));
        }
    }

    private static string FormatOffset(TimeSpan offset) =>
        offset.TotalHours >= 1
            ? offset.ToString(@"h\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture)
            : offset.ToString(@"m\:ss", System.Globalization.CultureInfo.InvariantCulture);

    public int Start()
    {
        foreach (var source in Sources)
        {
            source.ArmTimeline();
        }

        Clock.Restart();
        var startedCount = 0;
        foreach (var source in Sources)
        {
            if (source.TryStart())
            {
                startedCount++;
                logger.LogInformation("{SourceName} capture started with format {CaptureFormat}", source.Name, source.Recorder.WaveFormat);
            }
        }

        if (startedCount > 0)
        {
            pumpTask = Task.Run(() => PumpAsync(sessionCancellation.Token));
            StartProcessMonitorIfNeeded();
        }
        else
        {
            Clock.Stop();
        }

        return startedCount;
    }

    public async Task<long> StopAndFinalizeSourcesAsync(CancellationToken cancellationToken)
    {
        Volatile.Write(ref stopping, 1);
        Clock.Stop();
        var targetFrames = Math.Max(1, (long)Math.Round(Clock.Elapsed.TotalSeconds * RealtimeSourceWriter.SampleRate));

        try
        {
            foreach (var source in Sources)
            {
                await source.StopAsync(cancellationToken);
            }

            // RealtimeCaptureMixer intentionally retains a 50 ms pre-roll cushion. Let its
            // wall clock release that final buffered cushion before freezing the writer pump.
            await Task.Delay(TimeSpan.FromMilliseconds(60), cancellationToken);
        }
        finally
        {
            // Always tear the pipeline down and close the WAV/native handles, even if the wait above
            // was cancelled — otherwise a leaked WaveFileWriter keeps the source file locked and its
            // header stale until finalization.
            sessionCancellation.Cancel();
            await AwaitQuietly(pumpTask);
            await AwaitQuietly(processMonitorTask);

            foreach (var source in Sources)
            {
                source.Writer.CompleteTo(targetFrames);
                source.Writer.Dispose();
            }

            foreach (var source in Sources)
            {
                await source.DisposeAsync();
            }
        }

        return targetFrames;
    }

    private static async Task AwaitQuietly(Task? task)
    {
        if (task is null)
        {
            return;
        }

        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
            // Expected during orderly shutdown.
        }
    }

    public async Task AbortAsync()
    {
        Volatile.Write(ref stopping, 1);
        Clock.Stop();
        sessionCancellation.Cancel();
        foreach (var source in Sources)
        {
            try
            {
                await source.StopAsync(CancellationToken.None);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Failed to stop {SourceName} while aborting", source.Name);
            }

            source.Writer.Dispose();
            await source.DisposeAsync();
        }
    }

    public IReadOnlyList<string> GetIssues() => issues.ToArray();

    public void Dispose() => sessionCancellation.Dispose();

    private async Task PumpAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
        var nextFlush = TimeSpan.FromSeconds(5);
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            var targetFrames = (long)Math.Floor(Clock.Elapsed.TotalSeconds * RealtimeSourceWriter.SampleRate);
            foreach (var source in Sources)
            {
                source.Writer.DrainUpTo(targetFrames);
                if (source.Writer.ConsumeBufferPressureAlert())
                {
                    reportIssue($"{source.Name} buffer reached capacity; one or more packets may have been dropped.", null);
                }
            }

            if (Clock.Elapsed >= nextFlush)
            {
                foreach (var source in Sources)
                {
                    source.Writer.Flush();
                }

                nextFlush += TimeSpan.FromSeconds(5);
            }
        }
    }

    private void StartProcessMonitorIfNeeded()
    {
        if (Request.ComputerAudioMode != ComputerAudioMode.Process || Request.Process is null)
        {
            return;
        }

        processMonitorTask = Task.Run(async () =>
        {
            try
            {
                using var process = Process.GetProcessById(Request.Process.ProcessId);
                await process.WaitForExitAsync(sessionCancellation.Token);
                var message = $"{Request.Process.DisplayName} exited; its track will contain silence while other capture continues.";
                reportIssue(message, null);
                logger.LogWarning("Selected process {ProcessName} ({ProcessId}) exited during recording", Request.Process.ProcessName, Request.Process.ProcessId);
            }
            catch (ArgumentException)
            {
                reportIssue($"{Request.Process.DisplayName} exited before monitoring began.", null);
            }
        }, sessionCancellation.Token);
    }
}
