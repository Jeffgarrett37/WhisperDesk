using Microsoft.Extensions.Logging;
using NAudio.Wave;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Monitoring;

/// <summary>
/// Idle input meters. Opens the selected microphone and computer source through the same endpoint
/// factory and process-loopback builder a recording uses, but only reads each packet's peak: there is no
/// writer, no file, no mixer and no timeline, so it can never touch a recording.
/// <para>
/// All opening and closing runs under one gate, so the captures are only ever changed one operation at a
/// time, and <see cref="StopAsync"/> bumps a generation counter first so any queued or in-flight start
/// gives up. The owner (the main view model) is responsible for the policy: run only while the setup
/// view is visible and the window is not minimised, and stop and await before a recording starts.
/// </para>
/// </summary>
public sealed class InputLevelMonitor : IInputLevelMonitor
{
    /// <summary>How long a target must stay unchanged before captures are (re)opened.</summary>
    public static readonly TimeSpan DefaultDebounce = TimeSpan.FromMilliseconds(250);

    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MeterHalfLife = TimeSpan.FromMilliseconds(180);

    private readonly ILogger<InputLevelMonitor> logger;
    private readonly ICaptureEndpointFactory endpoints;
    private readonly IProcessLoopbackFactory processLoopback;
    private readonly TimeSpan debounce;
    private readonly TimeProvider clock;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly object sync = new();
    private readonly HashSet<string> reportedFailures = new(StringComparer.Ordinal);
    private CancellationTokenSource? pendingDelay;
    private int generation;
    private int disposed;
    private MonitorChannel? microphone;
    private MonitorChannel? computer;
    private int opening;

    public InputLevelMonitor(
        ILogger<InputLevelMonitor> logger,
        ICaptureEndpointFactory? endpointFactory = null,
        IProcessLoopbackFactory? processLoopbackFactory = null,
        TimeSpan? debounce = null,
        TimeProvider? timeProvider = null)
    {
        this.logger = logger;
        endpoints = endpointFactory ?? new WasapiCaptureEndpointFactory();
        processLoopback = processLoopbackFactory ?? new WasapiProcessLoopbackFactory();
        this.debounce = debounce ?? DefaultDebounce;
        clock = timeProvider ?? TimeProvider.System;
    }

    public InputLevels Levels
    {
        get
        {
            var mic = Volatile.Read(ref microphone);
            var computerChannel = Volatile.Read(ref computer);
            return new InputLevels(
                mic?.Peak ?? 0f,
                mic?.State ?? InputMeterState.Off,
                computerChannel?.Peak ?? 0f,
                computerChannel?.State ?? InputMeterState.Off);
        }
    }

    public bool IsRunning =>
        Volatile.Read(ref opening) != 0 || Volatile.Read(ref microphone) is not null || Volatile.Read(ref computer) is not null;

    public void SetTarget(InputMonitorTarget? target)
    {
        if (Volatile.Read(ref disposed) != 0)
        {
            return;
        }

        int thisGeneration;
        CancellationToken token;
        lock (sync)
        {
            thisGeneration = Interlocked.Increment(ref generation);
            pendingDelay?.Cancel();
            pendingDelay?.Dispose();
            pendingDelay = new CancellationTokenSource();
            token = pendingDelay.Token;
        }

        // Started, not awaited: ApplyAsync observes every exception itself.
        _ = ApplyAsync(target, thisGeneration, token);
    }

    public async Task StopAsync()
    {
        lock (sync)
        {
            Interlocked.Increment(ref generation);
            pendingDelay?.Cancel();
            pendingDelay?.Dispose();
            pendingDelay = null;
        }

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await CloseCapturesAsync().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        await StopAsync().ConfigureAwait(false);
    }

    private async Task ApplyAsync(InputMonitorTarget? target, int thisGeneration, CancellationToken token)
    {
        try
        {
            if (target is not null)
            {
                await Task.Delay(debounce, token).ConfigureAwait(false);
            }

            // A stop is never cancelled by a later target: it just waits its turn behind a start in progress.
            await gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                if (thisGeneration != Volatile.Read(ref generation))
                {
                    return;
                }

                await CloseCapturesAsync().ConfigureAwait(false);
                if (target is not null)
                {
                    await OpenCapturesAsync(target, thisGeneration).ConfigureAwait(false);
                }
            }
            finally
            {
                gate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded during the debounce; the newer call owns the outcome.
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The input level monitor could not apply its target");
        }
    }

    private async Task OpenCapturesAsync(InputMonitorTarget target, int thisGeneration)
    {
        Volatile.Write(ref opening, 1);
        try
        {
            if (target.MicrophoneDeviceId is { Length: > 0 } micId)
            {
                var channel = await OpenChannelAsync(
                    "Microphone",
                    $"mic:{micId}",
                    () => Task.FromResult(endpoints.Open(RecordingSourceKind.Microphone, micId)),
                    thisGeneration).ConfigureAwait(false);
                Volatile.Write(ref microphone, channel);
            }

            if (thisGeneration != Volatile.Read(ref generation))
            {
                return;
            }

            if (target.ComputerMode == ComputerAudioMode.System && target.OutputDeviceId is { Length: > 0 } outputId)
            {
                var channel = await OpenChannelAsync(
                    "Computer audio",
                    $"system:{outputId}",
                    () => Task.FromResult(endpoints.Open(RecordingSourceKind.ComputerAudio, outputId)),
                    thisGeneration).ConfigureAwait(false);
                Volatile.Write(ref computer, channel);
            }
            else if (target.ComputerMode == ComputerAudioMode.Process && target.ProcessId is { } processId)
            {
                var channel = await OpenChannelAsync(
                    "Computer audio",
                    $"process:{processId}",
                    () => processLoopback.OpenAsync(processId),
                    thisGeneration).ConfigureAwait(false);
                Volatile.Write(ref computer, channel);
            }

            if (microphone is not null || computer is not null)
            {
                logger.LogInformation(
                    "Input level monitor started (microphone {Microphone}, computer audio {ComputerMode})",
                    microphone?.State.ToString() ?? "off",
                    computer?.State.ToString() ?? "off");
            }
        }
        finally
        {
            Volatile.Write(ref opening, 0);
        }
    }

    private async Task<MonitorChannel?> OpenChannelAsync(
        string name,
        string failureKey,
        Func<Task<CaptureEndpoint>> open,
        int thisGeneration)
    {
        CaptureEndpoint? endpoint = null;
        try
        {
            endpoint = await open().ConfigureAwait(false);
            var format = endpoint.Recorder.WaveFormat;
            if (!AudioLevel.IsSupported(format))
            {
                throw new NotSupportedException($"The {format.Encoding} {format.BitsPerSample}-bit capture format cannot be metered.");
            }

            if (thisGeneration != Volatile.Read(ref generation))
            {
                // Superseded while opening: give the endpoint straight back without ever starting it.
                await ReleaseEndpointAsync(endpoint).ConfigureAwait(false);
                return null;
            }

            var channel = new MonitorChannel(endpoint, new DecayingPeak(clock, MeterHalfLife), format, ex => OnUnexpectedStop(name, failureKey, ex));
            channel.Start();
            endpoint = null;
            return channel;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (endpoint is not null)
            {
                await ReleaseEndpointAsync(endpoint).ConfigureAwait(false);
            }

            ReportFailureOnce(name, failureKey, exception);
            return MonitorChannel.Failed();
        }
    }

    private void OnUnexpectedStop(string name, string failureKey, Exception? exception) =>
        ReportFailureOnce(name, failureKey, exception ?? new InvalidOperationException("The capture stopped by itself."));

    private void ReportFailureOnce(string name, string failureKey, Exception exception)
    {
        bool first;
        lock (reportedFailures)
        {
            first = reportedFailures.Add(failureKey);
        }

        if (first)
        {
            // Once per device, so a meter that keeps failing never floods the log. The user sees a dash.
            logger.LogWarning(exception, "{Source} could not be metered before recording ({FailureKey}); its meter shows a dash", name, failureKey);
        }
    }

    private async Task CloseCapturesAsync()
    {
        var mic = Interlocked.Exchange(ref microphone, null);
        var computerChannel = Interlocked.Exchange(ref computer, null);
        if (mic is null && computerChannel is null)
        {
            return;
        }

        if (mic is not null)
        {
            await CloseChannelAsync(mic).ConfigureAwait(false);
        }

        if (computerChannel is not null)
        {
            await CloseChannelAsync(computerChannel).ConfigureAwait(false);
        }

        logger.LogInformation("Input level monitor stopped");
    }

    private async Task CloseChannelAsync(MonitorChannel channel)
    {
        if (channel.Endpoint is null)
        {
            return;
        }

        channel.Stop();
        await ReleaseEndpointAsync(channel.Endpoint).ConfigureAwait(false);
    }

    private async Task ReleaseEndpointAsync(CaptureEndpoint endpoint)
    {
        try
        {
            // A device that hangs on close must never hold up a recording, so the wait is bounded.
            await endpoint.Recorder.DisposeAsync().AsTask().WaitAsync(CloseTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            logger.LogWarning("An input meter capture did not close within {Seconds} s; continuing", CloseTimeout.TotalSeconds);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "An input meter capture failed to close cleanly");
        }
        finally
        {
            try
            {
                endpoint.Device?.Dispose();
            }
            catch (Exception exception)
            {
                logger.LogDebug(exception, "Disposing an input meter device failed");
            }
        }
    }

    /// <summary>One metered source: its open endpoint, its decaying peak, and the packet handler feeding it.</summary>
    private sealed class MonitorChannel
    {
        private readonly DecayingPeak? peak;
        private readonly WaveFormat? format;
        private readonly Action<Exception?>? onUnexpectedStop;
        private int stopping;
        private int dropped;

        public MonitorChannel(CaptureEndpoint endpoint, DecayingPeak peak, WaveFormat format, Action<Exception?> onUnexpectedStop)
        {
            Endpoint = endpoint;
            this.peak = peak;
            this.format = format;
            this.onUnexpectedStop = onUnexpectedStop;
            endpoint.Recorder.DataAvailable += OnData;
            endpoint.Recorder.RecordingStopped += OnStopped;
        }

        private MonitorChannel()
        {
        }

        public CaptureEndpoint? Endpoint { get; }

        public InputMeterState State =>
            Endpoint is null || Volatile.Read(ref dropped) != 0 ? InputMeterState.Unavailable : InputMeterState.Live;

        public float Peak => peak?.Current ?? 0f;

        public static MonitorChannel Failed() => new();

        public void Start() => Endpoint!.Recorder.StartRecording();

        public void Stop()
        {
            Volatile.Write(ref stopping, 1);
            var recorder = Endpoint!.Recorder;
            recorder.DataAvailable -= OnData;
            try
            {
                recorder.StopRecording();
            }
            catch (Exception)
            {
                // Closing continues with DisposeAsync; a recorder that will not stop cleanly is still disposed.
            }

            recorder.RecordingStopped -= OnStopped;
        }

        // Runs on the capture thread: only the packet's peak, never any wait.
        private void OnData(ReadOnlySpan<byte> data) => peak!.Offer(AudioLevel.PeakOf(data, format!));

        private void OnStopped(object? sender, StoppedEventArgs args)
        {
            if (Volatile.Read(ref stopping) != 0)
            {
                return;
            }

            Volatile.Write(ref dropped, 1);
            onUnexpectedStop!(args.Exception);
        }
    }
}
