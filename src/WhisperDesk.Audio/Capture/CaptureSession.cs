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
    Action<string, Exception?> reportIssue,
    IAudioEndpointProbe endpointProbe,
    Action? onNoSourceTimeout = null,
    TimeSpan? reconnectProbeInterval = null,
    TimeSpan? noSourceTimeout = null,
    TimeSpan? rapidRedropWindow = null,
    TimeSpan? stableUptime = null,
    TimeSpan? maxReconnectInterval = null,
    Action<string>? requestAutomaticStop = null,
    TimeSpan? maxDuration = null) : IDisposable
{
    private int automaticStopRequested;
    private readonly CancellationTokenSource sessionCancellation = new();
    private readonly ConcurrentQueue<string> issues = new();
    private readonly Dictionary<RecordingSourceKind, DeviceReconnectPolicy> reconnectPolicies =
        sources.ToDictionary(
            source => source.Kind,
            _ => new DeviceReconnectPolicy(reconnectProbeInterval, rapidRedropWindow, stableUptime, maxReconnectInterval));
    private readonly NoSourceWatchdog noSourceWatchdog = new(noSourceTimeout);
    private long autoStopRemainingTicks = -1;
    private Task? pumpTask;
    private Task? processMonitorTask;
    private Task? reconnectTask;
    private int stopping;

    public RecordingPaths Paths { get; } = paths;

    public RecordingRequest Request { get; } = request;

    public RecordingMetadata Metadata { get; } = metadata;

    public IReadOnlyList<CaptureSource> Sources { get; } = sources;

    public Stopwatch Clock { get; } = new();

    public bool IsStopping => Volatile.Read(ref stopping) != 0;

    public float MicrophoneLevel => Sources.FirstOrDefault(source => source.Kind == RecordingSourceKind.Microphone)?.Writer.Level ?? 0f;

    public float ComputerLevel => Sources.FirstOrDefault(source => source.Kind == RecordingSourceKind.ComputerAudio)?.Writer.Level ?? 0f;

    /// <summary>
    /// How long until the recording is stopped automatically because no source is running, or
    /// <see langword="null"/> while at least one source is live. Updated by the pump.
    /// </summary>
    public TimeSpan? AutoStopRemaining
    {
        get
        {
            var ticks = Interlocked.Read(ref autoStopRemainingTicks);
            return ticks < 0 ? null : TimeSpan.FromTicks(ticks);
        }
    }

    public bool MicrophoneActive => Sources.Any(source => source.Kind == RecordingSourceKind.Microphone && source.Started);

    public bool ComputerActive => Sources.Any(source => source.Kind == RecordingSourceKind.ComputerAudio && source.Started);

    public void AddIssue(string message) => issues.Enqueue(message);

    public SourceDeviceStatus? GetDeviceStatus(RecordingSourceKind kind)
    {
        var source = Sources.FirstOrDefault(candidate => candidate.Kind == kind);
        return source is null
            ? null
            : new SourceDeviceStatus(
                source.DeviceId,
                source.FriendlyName,
                source.SupportsSwitching,
                source.Disconnected,
                reconnectPolicies[kind].RapidRedrops > 0);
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

        if (device.Id is not null && source.IsCapturingFrom(device.Id))
        {
            // Already recording from it: leave the working endpoint, the back-off and the metadata alone.
            return new CaptureSwitchResult(SwitchOutcome.AlreadyActive);
        }

        var policy = reconnectPolicies[kind];
        var isUserPick = reason == DeviceChangeReasons.User;
        var rearm = (Id: policy.TargetDeviceId, Name: policy.TargetFriendlyName);
        if (isUserPick)
        {
            // Choosing a device is the user taking over: stop waiting for the dropped one to return,
            // and forget any flapping that came before.
            policy.Cancel();
            policy.ResetBackoff();
        }

        var deviceId = device.Id!;
        var result = await source.SwitchToAsync(
            deviceId,
            device.FriendlyName,
            cancellationToken,
            isUserPick ? null : () => policy.Wants(deviceId));
        if (isUserPick && !result.Succeeded && rearm.Id is not null && source.Disconnected)
        {
            // The pick did not work and the source is still without a device, so keep waiting for the original.
            policy.Arm(rearm.Id, rearm.Name, source.SupportsSwitching, Clock.Elapsed);
        }

        if (result.Outcome == SwitchOutcome.Switched)
        {
            policy.Cancel();
            var offset = Clock.Elapsed;
            if (reason == DeviceChangeReasons.Reconnect)
            {
                policy.NoteReconnected(offset);
            }

            RecordDeviceChange(source, device.Id, device.FriendlyName, offset, reason);
            logger.LogInformation(
                "{SourceName} switched to {DeviceName} ({DeviceId}) at {OffsetSeconds:F1}s; capture format {CaptureFormat}; reason {Reason}",
                source.Name,
                device.FriendlyName,
                device.Id,
                offset.TotalSeconds,
                source.Recorder.WaveFormat,
                reason);
            if (!policy.IsFlapping)
            {
                // Once a source is flapping, its per-cycle lines are replaced by one summary (see HandleSourceDropped).
                AddIssue($"{source.Name} switched to {device.FriendlyName} at {FormatOffset(offset)} ({reason}).");
            }
        }
        else if (result.Outcome is SwitchOutcome.OpenFailed or SwitchOutcome.StartFailed)
        {
            if (isUserPick)
            {
                reportIssue($"{source.Name} could not switch to {device.FriendlyName}: {result.Error}", null);
            }
            else
            {
                // An automatic retry repeats every probe interval; keep it out of the recording's issue list.
                logger.LogInformation(
                    "{SourceName} could not reconnect to {DeviceName}: {Error}; will retry",
                    source.Name,
                    device.FriendlyName,
                    result.Error);
            }
        }

        return result;
    }

    /// <summary>
    /// Handles a recorder that stopped by itself. A vanished device is expected (an unplugged headset),
    /// so it is a warning, not an error; the track carries silence while the user picks another device
    /// or the original returns. A source that follows an application has no device to return to and
    /// keeps the plain unexpected-stop report.
    /// </summary>
    public void HandleSourceDropped(CaptureSource source, Exception? exception)
    {
        if (IsStopping)
        {
            return;
        }

        if (!source.SupportsSwitching)
        {
            reportIssue($"{source.Name} stopped unexpectedly", exception);
            return;
        }

        var offset = Clock.Elapsed;
        RecordDeviceChange(source, source.DeviceId, source.FriendlyName, offset, DeviceChangeReasons.Disconnect);
        var policy = reconnectPolicies[source.Kind];
        policy.Arm(source.DeviceId, source.FriendlyName, source.SupportsSwitching, offset);
        var rapidRedrops = policy.RapidRedrops;
        if (rapidRedrops > DeviceReconnectPolicy.MaxReportedRapidRedrops)
        {
            // A flapping endpoint (a Bluetooth headset coming and going) would otherwise add a line per cycle.
            // The log keeps every drop; the recording's issue list gets one summary when the run is recognised.
            logger.LogInformation(
                "{SourceName} dropped again at {OffsetSeconds:F1}s (rapid re-drop {Count}); next probe in {IntervalSeconds:F0}s",
                source.Name,
                offset.TotalSeconds,
                rapidRedrops,
                policy.CurrentInterval.TotalSeconds);
            if (rapidRedrops == DeviceReconnectPolicy.MaxReportedRapidRedrops + 1)
            {
                reportIssue($"{source.Name} keeps disconnecting; retrying every {policy.CurrentInterval.TotalSeconds:F0} s", null);
            }

            return;
        }

        if (CaptureFailure.IsDeviceInvalidated(exception))
        {
            reportIssue(
                $"{source.Name} disconnected ({source.FriendlyName}) at {FormatOffset(offset)}; its track is silent until a device is chosen or it returns.",
                null);
        }
        else
        {
            reportIssue($"{source.Name} stopped unexpectedly at {FormatOffset(offset)}; its track is silent until a device is chosen or it returns", exception);
        }
    }

    /// <summary>
    /// Adds a marker at the shared recording clock's current elapsed time (the value the live view shows).
    /// Returns <c>null</c> once the session is stopping. Never touches a capture callback; the list is
    /// written with the rest of the metadata when the recording is finalized.
    /// </summary>
    public RecordingMarker? AddMarker()
    {
        if (IsStopping)
        {
            return null;
        }

        var marker = new RecordingMarker((long)Math.Round(Clock.Elapsed.TotalMilliseconds));
        lock (Metadata.Markers)
        {
            Metadata.Markers.Add(marker);
        }

        return marker;
    }

    public int MarkerCount
    {
        get
        {
            lock (Metadata.Markers)
            {
                return Metadata.Markers.Count;
            }
        }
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
            reconnectTask = Task.Run(() => ReconnectLoopAsync(sessionCancellation.Token));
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
            await AwaitQuietly(reconnectTask);
            await AwaitQuietly(processMonitorTask);

            foreach (var source in Sources)
            {
                try
                {
                    source.Writer.CompleteTo(targetFrames);
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Finalizing the {SourceName} track failed", source.Name);
                    AddIssue($"{source.Name} track could not be completed: {exception.Message}");
                }

                try
                {
                    source.Writer.Dispose();
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Closing the {SourceName} track failed", source.Name);
                    AddIssue($"{source.Name} track could not be closed: {exception.Message}");
                }
            }

            foreach (var source in Sources)
            {
                try
                {
                    await source.DisposeAsync();
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Disposing {SourceName} failed", source.Name);
                }
            }
        }

        return targetFrames;
    }

    private async Task AwaitQuietly(Task? task)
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
        catch (Exception exception)
        {
            logger.LogError(exception, "A capture background task ended with an error");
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

    /// <summary>
    /// Every probe interval, looks for a dropped endpoint that has come back and, if the user has not
    /// picked something else, rebinds the source to it. Never lets an exception escape unobserved.
    /// </summary>
    private async Task ReconnectLoopAsync(CancellationToken cancellationToken)
    {
        var interval = reconnectProbeInterval ?? DeviceReconnectPolicy.ProbeInterval;
        var tick = TimeSpan.FromMilliseconds(Math.Clamp(interval.TotalMilliseconds / 4, 10, 500));
        using var timer = new PeriodicTimer(tick);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                foreach (var source in Sources)
                {
                    var policy = reconnectPolicies[source.Kind];
                    if (!policy.ShouldProbe(Clock.Elapsed, out var deviceId) || IsStopping)
                    {
                        continue;
                    }

                    try
                    {
                        if (!endpointProbe.IsActive(deviceId))
                        {
                            continue;
                        }

                        var name = policy.TargetFriendlyName ?? source.FriendlyName ?? deviceId;
                        await SwitchSourceAsync(source.Kind, new AudioDeviceInfo(deviceId, name), DeviceChangeReasons.Reconnect, cancellationToken);
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        logger.LogWarning(exception, "Reconnecting {SourceName} failed; it will be retried", source.Name);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Orderly shutdown.
        }
    }

    /// <summary>
    /// Runs on the pump. Asks for the recording to be stopped once every source has been dead for the
    /// whole timeout; the request must not be awaited here, because stopping waits for this pump to end.
    /// </summary>
    private void CheckNoSourceTimeout(TimeSpan now)
    {
        var timedOut = noSourceWatchdog.Update(Sources.Any(source => source.IsLive), now);
        var remaining = noSourceWatchdog.Remaining(now);
        Interlocked.Exchange(ref autoStopRemainingTicks, remaining?.Ticks ?? -1);
        if (timedOut && !IsStopping)
        {
            logger.LogWarning(
                "No audio source has been running for {TimeoutMinutes:F0} minutes; stopping the recording",
                noSourceWatchdog.Timeout.TotalMinutes);
            onNoSourceTimeout?.Invoke();
        }
    }

    private async Task PumpAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
        var nextFlush = TimeSpan.FromSeconds(5);
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            try
            {
                var elapsed = Clock.Elapsed;
                CheckNoSourceTimeout(elapsed);
                var limit = maxDuration ?? RealtimeSourceWriter.MaxDuration;
                if (elapsed >= limit && RequestAutomaticStop(RecordingService.MaxDurationStopIssue))
                {
                    logger.LogWarning("The recording reached the {MaxHours:F1}-hour limit; stopping the recording", limit.TotalHours);
                }

                var targetFrames = (long)Math.Floor(elapsed.TotalSeconds * RealtimeSourceWriter.SampleRate);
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
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "The capture writer pump failed");
                reportIssue("Audio could not be written; the recording was stopped", exception);
                RequestAutomaticStop(RecordingService.WriteFailureStopIssue);
                return;
            }
        }
    }

    /// <summary>Asks the owner to stop the recording, at most once per session. True when this call made the request.</summary>
    private bool RequestAutomaticStop(string issue)
    {
        if (IsStopping || Interlocked.Exchange(ref automaticStopRequested, 1) != 0)
        {
            return false;
        }

        requestAutomaticStop?.Invoke(issue);
        return true;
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
