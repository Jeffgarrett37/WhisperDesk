using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using WhisperDesk.Audio.Models;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Audio.Capture;

public sealed class RecordingService(
    IRecordingStorage storage,
    RecordingStateMachine stateMachine,
    ILogger<RecordingService> logger,
    ICaptureEndpointFactory? endpointFactory = null,
    IAudioEndpointProbe? endpointProbe = null,
    TimeSpan? noSourceTimeout = null,
    TimeSpan? reconnectProbeInterval = null) : IRecordingService
{
    private readonly SemaphoreSlim operationGate = new(1, 1);
    private readonly ICaptureEndpointFactory endpoints = endpointFactory ?? new WasapiCaptureEndpointFactory();
    private readonly IAudioEndpointProbe probe = endpointProbe ?? new WindowsAudioEndpointProbe();
    private Task? autoStopTask;
    private CaptureSession? session;
    private string status = "Ready to record";
    private bool disposed;

    public RecordingProgress Progress
    {
        get
        {
            var currentSession = session;
            return new RecordingProgress(
                stateMachine.State,
                currentSession?.Clock.Elapsed ?? LastRecording?.Duration ?? TimeSpan.Zero,
                currentSession?.MicrophoneLevel ?? 0f,
                currentSession?.ComputerLevel ?? 0f,
                currentSession?.MicrophoneActive ?? false,
                currentSession?.ComputerActive ?? false,
                Volatile.Read(ref status),
                currentSession?.Paths.DirectoryPath ?? LastRecording?.DirectoryPath,
                currentSession?.GetDeviceStatus(RecordingSourceKind.Microphone),
                currentSession?.GetDeviceStatus(RecordingSourceKind.ComputerAudio),
                currentSession?.AutoStopRemaining,
                currentSession?.MarkerCount ?? 0);
        }
    }

    public RecordingMarker? AddMarker()
    {
        var currentSession = session;
        return stateMachine.State == RecordingState.Recording ? currentSession?.AddMarker() : null;
    }

    public RecordingCatalogItem? LastRecording { get; private set; }

    public async Task StartAsync(RecordingRequest request, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        request.Validate();
        await operationGate.WaitAsync(cancellationToken);
        try
        {
            stateMachine.TransitionTo(RecordingState.Preparing);
            Volatile.Write(ref status, "Preparing audio sources…");
            LastRecording = null;

            if (request.ComputerAudioMode == ComputerAudioMode.Process && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            {
                throw new PlatformNotSupportedException("Specific-application audio requires Windows 10 build 19041 or later.");
            }

            var createdAt = DateTimeOffset.Now;
            var recordingPaths = await storage.CreateSessionAsync(createdAt, cancellationToken);
            var metadata = CreateMetadata(recordingPaths.Id, createdAt, request);
            await storage.SaveMetadataAsync(recordingPaths, metadata, cancellationToken);

            var sources = new List<CaptureSource>();
            CaptureSession? pendingSession = null;
            try
            {
                if (request.IsMicrophoneEnabled)
                {
                    var microphone = await TryCreateMicrophoneAsync(request, recordingPaths, metadata, () => pendingSession?.IsStopping ?? false, cancellationToken);
                    if (microphone is not null)
                    {
                        sources.Add(microphone);
                    }
                }

                if (request.IsComputerAudioEnabled)
                {
                    var computer = await TryCreateComputerAudioAsync(request, recordingPaths, metadata, () => pendingSession?.IsStopping ?? false, cancellationToken);
                    if (computer is not null)
                    {
                        sources.Add(computer);
                    }
                }

                if (sources.Count == 0)
                {
                    throw new InvalidOperationException("No selected audio source could be opened. See the log for device errors.");
                }

                pendingSession = new CaptureSession(
                    recordingPaths,
                    request,
                    metadata,
                    sources,
                    logger,
                    ReportSourceIssue,
                    probe,
                    () => RequestAutomaticStop(NoSourceStopIssue),
                    reconnectProbeInterval,
                    noSourceTimeout,
                    requestAutomaticStop: RequestAutomaticStop);
                session = pendingSession;
                var started = pendingSession.Start();
                if (started == 0)
                {
                    throw new InvalidOperationException("No selected audio source could be started.");
                }

                stateMachine.TransitionTo(RecordingState.Recording);
                metadata.State = RecordingState.Recording;
                await storage.SaveMetadataAsync(recordingPaths, metadata, cancellationToken);
                Volatile.Write(ref status, started == sources.Count ? "Recording" : "Recording with a source warning");
                logger.LogInformation(
                    "Recording {RecordingId} started at {Destination}; working format {WorkingFormat}",
                    metadata.Id,
                    recordingPaths.DirectoryPath,
                    RealtimeSourceWriter.WorkingFormat);
            }
            catch
            {
                metadata.Errors.AddRange(pendingSession?.GetIssues() ?? []);
                metadata.State = RecordingState.Error;
                await storage.SaveMetadataAsync(recordingPaths, metadata, CancellationToken.None);
                if (pendingSession is not null)
                {
                    await pendingSession.AbortAsync();
                    pendingSession.Dispose();
                }
                else
                {
                    foreach (var source in sources)
                    {
                        source.Writer.Dispose();
                        await source.DisposeAsync();
                    }
                }

                session = null;
                throw;
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Unable to start recording");
            Volatile.Write(ref status, exception.Message);
            if (stateMachine.CanTransitionTo(RecordingState.Error))
            {
                stateMachine.TransitionTo(RecordingState.Error);
            }

            throw;
        }
        finally
        {
            operationGate.Release();
        }
    }

    public Task<RecordingCatalogItem?> StopAsync(CancellationToken cancellationToken = default) =>
        StopCoreAsync(automaticStopIssue: null, cancellationToken);

    /// <param name="automaticStopIssue">
    /// Recorded in the metadata when this stop was not the user's, and only if this call is the one that
    /// actually ends the recording (a user stop that got there first leaves it out).
    /// </param>
    private async Task<RecordingCatalogItem?> StopCoreAsync(string? automaticStopIssue, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        await operationGate.WaitAsync(cancellationToken);
        try
        {
            if (stateMachine.State is not (RecordingState.Recording or RecordingState.Preparing) || session is null)
            {
                return LastRecording;
            }

            stateMachine.TransitionTo(RecordingState.Stopping);
            Volatile.Write(ref status, "Finalizing recording…");
            var currentSession = session;
            if (automaticStopIssue is not null)
            {
                currentSession.AddIssue(automaticStopIssue);
            }

            try
            {
                var targetFrames = await currentSession.StopAndFinalizeSourcesAsync(cancellationToken);
                var microphoneFile = currentSession.Sources.Any(source => source.Kind == RecordingSourceKind.Microphone)
                    ? currentSession.Paths.MicrophoneFile
                    : null;
                var computerFile = currentSession.Sources.Any(source => source.Kind == RecordingSourceKind.ComputerAudio)
                    ? currentSession.Paths.ComputerFile
                    : null;

                await SynchronizedMixWriter.CreateAsync(
                    microphoneFile,
                    computerFile,
                    currentSession.Paths.MixFile,
                    targetFrames,
                    cancellationToken);

                var metadata = currentSession.Metadata;
                metadata.DurationMs = (long)Math.Round(targetFrames * 1000d / RealtimeSourceWriter.SampleRate);
                metadata.MixFile = Path.GetFileName(currentSession.Paths.MixFile);
                metadata.Errors.AddRange(currentSession.GetIssues());
                metadata.State = RecordingState.Completed;
                await storage.SaveMetadataAsync(currentSession.Paths, metadata, cancellationToken);

                LastRecording = new RecordingCatalogItem(currentSession.Paths.DirectoryPath, metadata);
                currentSession.Dispose();
                session = null;
                stateMachine.TransitionTo(RecordingState.Completed);
                Volatile.Write(ref status, metadata.Errors.Count == 0 ? "Recording complete" : "Recording complete with warnings");
                logger.LogInformation(
                    "Recording {RecordingId} finalized: {DurationMs} ms at {Destination}",
                    metadata.Id,
                    metadata.DurationMs,
                    currentSession.Paths.DirectoryPath);
                return LastRecording;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Recording finalization failed");
                currentSession.Metadata.Errors.Add(exception.Message);
                // Leaving it Stopping lets startup recovery repair the source headers and rebuild the mix on the next launch instead of hiding audio that is on disk.
                currentSession.Metadata.State = RecordingState.Stopping;
                await storage.SaveMetadataAsync(currentSession.Paths, currentSession.Metadata, CancellationToken.None);
                currentSession.Dispose();
                session = null;
                stateMachine.TransitionTo(RecordingState.Error);
                Volatile.Write(ref status, $"Recording could not be finalized: {exception.Message}");
                throw;
            }
        }
        finally
        {
            operationGate.Release();
        }
    }

    public async Task<SourceSwitchResult> SwitchSourceDeviceAsync(
        RecordingSourceKind source,
        AudioDeviceInfo device,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(device);
        if (device.IsNone || !device.IsAvailable || device.Id is null)
        {
            return new SourceSwitchResult(false, "Select an available device.");
        }

        await operationGate.WaitAsync(cancellationToken);
        try
        {
            var currentSession = session;
            if (stateMachine.State != RecordingState.Recording || currentSession is null)
            {
                return new SourceSwitchResult(false, "Devices can only be switched while recording.");
            }

            var result = await currentSession.SwitchSourceAsync(source, device, DeviceChangeReasons.User, cancellationToken);
            if (result.Succeeded)
            {
                Volatile.Write(ref status, "Recording");
                return new SourceSwitchResult(true, null);
            }

            return new SourceSwitchResult(false, result.Error ?? "The device could not be used.");
        }
        finally
        {
            operationGate.Release();
        }
    }

    public void Reset()
    {
        if (stateMachine.State is RecordingState.Completed or RecordingState.Error)
        {
            stateMachine.TransitionTo(RecordingState.Idle);
            LastRecording = null;
            Volatile.Write(ref status, "Ready to record");
        }
    }

    /// <summary>The metadata issue written when the recording ended because no source was running.</summary>
    public const string NoSourceStopIssue = "Stopped automatically: no audio source for 5 minutes.";

    /// <summary>The metadata issue written when the recording reached the maximum length.</summary>
    public const string MaxDurationStopIssue = "Stopped automatically: recordings are limited to 3 hours.";

    /// <summary>The metadata issue written when the capture pump could not write audio to disk.</summary>
    public const string WriteFailureStopIssue = "Stopped automatically: audio could not be written to disk.";

    /// <summary>
    /// Called from the capture pump when the recording must end by itself (no source, length limit, write
    /// failure). The stop itself goes through <see cref="StopCoreAsync"/> (and so the operation gate) on a
    /// pool thread, because the stop waits for the very pump that raised this. Every exception is observed here.
    /// </summary>
    private void RequestAutomaticStop(string issue)
    {
        autoStopTask = Task.Run(async () =>
        {
            try
            {
                await StopCoreAsync(issue, CancellationToken.None);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Automatic stop failed");
            }
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed)
        {
            return;
        }

        if (stateMachine.State is RecordingState.Recording or RecordingState.Preparing)
        {
            await StopAsync();
        }

        if (autoStopTask is not null)
        {
            await autoStopTask;
        }

        await operationGate.WaitAsync();
        try
        {
            disposed = true;
        }
        finally
        {
            operationGate.Release();
            operationGate.Dispose();
        }
    }

    private async Task<CaptureSource?> TryCreateMicrophoneAsync(
        RecordingRequest request,
        RecordingPaths paths,
        RecordingMetadata metadata,
        Func<bool> isStopping,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var endpoint = endpoints.Open(RecordingSourceKind.Microphone, request.Microphone.Id!);
            try
            {
                var recorder = endpoint.Recorder;
                var writer = new RealtimeSourceWriter(recorder.WaveFormat, paths.MicrophoneFile);
                metadata.Microphone.File = Path.GetFileName(paths.MicrophoneFile);
                metadata.Microphone.RecordedFormat = ToMetadata(RealtimeSourceWriter.WorkingFormat);
                logger.LogInformation(
                    "Selected microphone {DeviceName} ({DeviceId}); capture format {CaptureFormat}",
                    request.Microphone.FriendlyName,
                    request.Microphone.Id,
                    recorder.WaveFormat);
                LogChannelFoldDown("Microphone", recorder.WaveFormat, writer);
                return new CaptureSource(
                    RecordingSourceKind.Microphone,
                    "Microphone",
                    recorder,
                    writer,
                    endpoint.Device,
                    request.Microphone.Id,
                    request.Microphone.FriendlyName,
                    endpoints,
                    isStopping,
                    ReportSourceIssue,
                    OnSourceDropped);
            }
            catch
            {
                await endpoint.Recorder.DisposeAsync();
                endpoint.Device?.Dispose();
                throw;
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            var message = $"Microphone unavailable: {exception.Message}";
            metadata.Errors.Add(message);
            logger.LogError(exception, "Failed to open microphone {DeviceId}", request.Microphone.Id);
            Volatile.Write(ref status, message);
            return null;
        }
    }

    private async Task<CaptureSource?> TryCreateComputerAudioAsync(
        RecordingRequest request,
        RecordingPaths paths,
        RecordingMetadata metadata,
        Func<bool> isStopping,
        CancellationToken cancellationToken)
    {
        CaptureEndpoint? endpoint = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? deviceId = null;
            string? friendlyName = null;
            if (request.ComputerAudioMode == ComputerAudioMode.System)
            {
                endpoint = endpoints.Open(RecordingSourceKind.ComputerAudio, request.OutputDevice!.Id!);
                deviceId = request.OutputDevice.Id;
                friendlyName = request.OutputDevice.FriendlyName;
                logger.LogInformation(
                    "Selected system output {DeviceName} ({DeviceId}); capture format {CaptureFormat}",
                    request.OutputDevice.FriendlyName,
                    request.OutputDevice.Id,
                    endpoint.Recorder.WaveFormat);
            }
            else
            {
                var process = request.Process!;
                var processRecorder = await new WasapiRecorderBuilder()
                    .WithProcessLoopback((uint)process.ProcessId, ProcessLoopbackMode.IncludeTargetProcessTree)
                    .WithFormat(RealtimeSourceWriter.WorkingFormat)
                    .WithBufferLength(100)
                    .WithMmcssThreadPriority("Audio")
                    .BuildAsync();
                endpoint = new CaptureEndpoint(new WasapiCaptureRecorder(processRecorder), null);
                logger.LogInformation(
                    "Selected process {ProcessName} ({ProcessId}, {ExecutablePath}); capture format {CaptureFormat}",
                    process.ProcessName,
                    process.ProcessId,
                    process.ExecutablePath,
                    endpoint.Recorder.WaveFormat);
            }

            var recorder = endpoint.Recorder;
            var writer = new RealtimeSourceWriter(recorder.WaveFormat, paths.ComputerFile);
            metadata.ComputerAudio.File = Path.GetFileName(paths.ComputerFile);
            metadata.ComputerAudio.RecordedFormat = ToMetadata(RealtimeSourceWriter.WorkingFormat);
            LogChannelFoldDown("Computer audio", recorder.WaveFormat, writer);
            var created = new CaptureSource(
                RecordingSourceKind.ComputerAudio,
                "Computer audio",
                recorder,
                writer,
                endpoint.Device,
                deviceId,
                friendlyName,
                deviceId is null ? null : endpoints,
                isStopping,
                ReportSourceIssue,
                OnSourceDropped);
            endpoint = null;
            return created;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            var message = $"Computer audio unavailable: {exception.Message}";
            metadata.Errors.Add(message);
            logger.LogError(exception, "Failed to open {ComputerAudioMode} computer audio", request.ComputerAudioMode);
            Volatile.Write(ref status, message);
            return null;
        }
        finally
        {
            if (endpoint is not null)
            {
                await endpoint.Recorder.DisposeAsync();
                endpoint.Device?.Dispose();
            }
        }
    }

    private void LogChannelFoldDown(string sourceName, WaveFormat captureFormat, RealtimeSourceWriter writer)
    {
        if (captureFormat.Channels <= RealtimeSourceWriter.Channels)
        {
            return;
        }

        logger.LogInformation(
            "{SourceName} reports {ChannelCount} capture channels; folding down to {MixerInputFormat} before the stereo working format",
            sourceName,
            captureFormat.Channels,
            writer.MixerInputFormat);
    }

    private void OnSourceDropped(CaptureSource source, Exception? exception)
    {
        var currentSession = session;
        if (currentSession is null)
        {
            ReportSourceIssue($"{source.Name} stopped unexpectedly", exception);
            return;
        }

        currentSession.HandleSourceDropped(source, exception);
    }

    private void ReportSourceIssue(string message, Exception? exception)
    {
        var detail = exception is null ? message : $"{message}: {exception.Message}";
        session?.AddIssue(detail);
        Volatile.Write(ref status, detail);
        if (exception is null)
        {
            logger.LogWarning("{SourceIssue}", message);
        }
        else
        {
            logger.LogError(exception, "{SourceIssue}", message);
        }
    }

    private static RecordingMetadata CreateMetadata(string id, DateTimeOffset createdAt, RecordingRequest request) => new()
    {
        Id = id,
        CreatedAt = createdAt,
        State = RecordingState.Preparing,
        Microphone = new MicrophoneMetadata
        {
            Enabled = request.IsMicrophoneEnabled,
            DeviceId = request.Microphone.Id,
            FriendlyName = request.Microphone.FriendlyName,
        },
        ComputerAudio = new ComputerAudioMetadata
        {
            Mode = request.ComputerAudioMode,
            DeviceId = request.OutputDevice?.Id,
            FriendlyName = request.OutputDevice?.FriendlyName,
            ProcessName = request.Process?.ProcessName,
            ProcessId = request.Process?.ProcessId,
            ExecutablePath = request.Process?.ExecutablePath,
        },
    };

    private static WaveFormatMetadata ToMetadata(WaveFormat format) =>
        new(format.SampleRate, format.Channels, format.BitsPerSample, format.Encoding.ToString());
}
