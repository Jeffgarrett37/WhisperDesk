using NAudio.Wave;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Capture;

internal enum SwitchOutcome
{
    /// <summary>The source now captures from the new endpoint.</summary>
    Switched,

    /// <summary>The source is already capturing from that endpoint, so nothing was touched.</summary>
    AlreadyActive,

    /// <summary>This source is not bound to a switchable endpoint (process loopback, or no factory).</summary>
    NotSupported,

    /// <summary>The recording is stopping, so the switch was abandoned.</summary>
    Abandoned,

    /// <summary>The new endpoint could not be opened; the previous endpoint was left untouched.</summary>
    OpenFailed,

    /// <summary>The previous endpoint was released but the new one did not start; the track is silent.</summary>
    StartFailed,
}

internal sealed record CaptureSwitchResult(SwitchOutcome Outcome, string? Error = null)
{
    public bool Succeeded => Outcome is SwitchOutcome.Switched or SwitchOutcome.AlreadyActive;
}

/// <summary>
/// One source track: a writer that owns the WAV file and the shared timeline, plus the recorder that
/// currently feeds it. The recorder can be replaced mid-recording (<see cref="SwitchToAsync"/>) without
/// touching the writer's file or clock.
/// </summary>
internal sealed class CaptureSource : IAsyncDisposable
{
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim switchGate = new(1, 1);
    private readonly Action<string, Exception?> reportUnexpectedStop;
    private readonly Action<CaptureSource, Exception?> onDropped;
    private readonly Func<bool> isSessionStopping;
    private readonly ICaptureEndpointFactory? endpointFactory;
    private RecorderBinding current;
    private int packetFailureReported;
    private int started;
    private int switching;
    private int disconnected;
    private int disposed;

    /// <param name="endpointFactory">
    /// Opens replacement endpoints. <see langword="null"/> for a source that follows an application
    /// rather than a device (process loopback), which therefore has nothing to switch.
    /// </param>
    /// <param name="onDropped">
    /// Called when the recorder stops although the session is neither stopping nor switching this
    /// source, with the exception the recorder reported (if any).
    /// </param>
    public CaptureSource(
        RecordingSourceKind kind,
        string name,
        ICaptureRecorder recorder,
        RealtimeSourceWriter writer,
        IDisposable? endpoint,
        string? deviceId,
        string? friendlyName,
        ICaptureEndpointFactory? endpointFactory,
        Func<bool> isSessionStopping,
        Action<string, Exception?> reportUnexpectedStop,
        Action<CaptureSource, Exception?> onDropped)
    {
        Kind = kind;
        Name = name;
        Writer = writer;
        DeviceId = deviceId;
        FriendlyName = friendlyName;
        this.endpointFactory = endpointFactory;
        this.isSessionStopping = isSessionStopping;
        this.reportUnexpectedStop = reportUnexpectedStop;
        this.onDropped = onDropped;
        current = Attach(new RecorderBinding(recorder, endpoint));
    }

    public RecordingSourceKind Kind { get; }

    public string Name { get; }

    public RealtimeSourceWriter Writer { get; }

    public ICaptureRecorder Recorder => Volatile.Read(ref current).Recorder;

    /// <summary>The endpoint currently (or, when dropped, last) bound to this source.</summary>
    public string? DeviceId { get; private set; }

    public string? FriendlyName { get; private set; }

    public bool SupportsSwitching => endpointFactory is not null && DeviceId is not null;

    public bool Started => Volatile.Read(ref started) != 0;

    /// <summary>
    /// <see cref="Started"/>, or a switch to another endpoint is in flight (the brief moment between the
    /// old recorder stopping and the new one starting). The no-source watchdog counts this as live, so a
    /// switch on a single-source recording does not flash the "recording stops in" countdown.
    /// </summary>
    public bool IsLive => Started || Volatile.Read(ref switching) != 0;

    /// <summary>True from an unexpected stop until a switch succeeds.</summary>
    public bool Disconnected => Volatile.Read(ref disconnected) != 0;

    /// <summary>
    /// True when this source is running and bound to <paramref name="deviceId"/>, so switching to it
    /// would only tear down a working endpoint and leave a silent gap. A dropped source is never
    /// "already active": re-picking its device is how the user asks for an immediate retry.
    /// </summary>
    public bool IsCapturingFrom(string deviceId) =>
        Started && !Disconnected && string.Equals(DeviceId, deviceId, StringComparison.OrdinalIgnoreCase);

    public void ArmTimeline() => Writer.Start();

    public bool TryStart()
    {
        var binding = Volatile.Read(ref current);
        Volatile.Write(ref started, 1);
        try
        {
            binding.Recorder.StartRecording();
            return Started;
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            Volatile.Write(ref started, 0);
            binding.Stopped.TrySetResult();
            reportUnexpectedStop($"{Name} could not start", exception);
            return false;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // Serialise with a switch in flight so a stop never races a recorder being replaced.
        await switchGate.WaitAsync(cancellationToken);
        try
        {
            var binding = Volatile.Read(ref current);
            if (!Started || binding.Stopped.Task.IsCompleted)
            {
                return;
            }

            try
            {
                binding.Recorder.StopRecording();
                await binding.Stopped.Task.WaitAsync(StopTimeout, cancellationToken);
            }
            catch (TimeoutException exception)
            {
                reportUnexpectedStop($"Timed out while stopping {Name}", exception);
            }
            catch (InvalidOperationException exception)
            {
                reportUnexpectedStop($"{Name} stop failed", exception);
            }
        }
        finally
        {
            switchGate.Release();
        }
    }

    /// <summary>
    /// Moves this source to another endpoint without touching its WAV file or the shared clock.
    /// The new endpoint is opened first, so a device that cannot be opened leaves the current one
    /// recording. The old recorder's stop is expected and is not reported as an unexpected stop.
    /// </summary>
    /// <param name="isStillWanted">
    /// Re-checked once this switch holds the source's gate; <see langword="false"/> abandons it. An
    /// automatic reconnect uses it so it cannot undo a device the user picked while it was queued.
    /// </param>
    public async Task<CaptureSwitchResult> SwitchToAsync(
        string deviceId,
        string? friendlyName,
        CancellationToken cancellationToken,
        Func<bool>? isStillWanted = null)
    {
        if (endpointFactory is null || DeviceId is null)
        {
            return new CaptureSwitchResult(SwitchOutcome.NotSupported, $"{Name} follows an application, not a device.");
        }

        await switchGate.WaitAsync(cancellationToken);
        try
        {
            if (isSessionStopping() || (isStillWanted is not null && !isStillWanted()))
            {
                return new CaptureSwitchResult(SwitchOutcome.Abandoned);
            }

            if (IsCapturingFrom(deviceId))
            {
                // Re-checked under the gate: a working endpoint is left alone, not reopened.
                return new CaptureSwitchResult(SwitchOutcome.AlreadyActive);
            }

            CaptureEndpoint endpoint;
            try
            {
                endpoint = endpointFactory.Open(Kind, deviceId);
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException)
            {
                return new CaptureSwitchResult(SwitchOutcome.OpenFailed, exception.Message);
            }

            var adopted = false;
            Volatile.Write(ref switching, 1);
            try
            {
                var old = Volatile.Read(ref current);
                if (Started && !old.Stopped.Task.IsCompleted)
                {
                    try
                    {
                        old.Recorder.StopRecording();
                        await old.Stopped.Task.WaitAsync(StopTimeout, cancellationToken);
                    }
                    catch (Exception exception) when (exception is TimeoutException or InvalidOperationException or System.Runtime.InteropServices.COMException)
                    {
                        // The old endpoint is being replaced anyway; whatever it still delivers is dropped below.
                    }
                }

                Volatile.Write(ref started, 0);

                // From here until the new endpoint is running the track is silent; if anything below
                // fails the user must be offered the picker again.
                Volatile.Write(ref disconnected, 1);
                Detach(old);
                await DisposeQuietly(old);

                try
                {
                    Writer.Rebind(endpoint.Recorder.WaveFormat);
                }
                catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ArgumentException)
                {
                    return new CaptureSwitchResult(SwitchOutcome.StartFailed, exception.Message);
                }

                var binding = Attach(new RecorderBinding(endpoint.Recorder, endpoint.Device));
                Volatile.Write(ref current, binding);
                adopted = true;
                DeviceId = deviceId;
                FriendlyName = friendlyName;

                Volatile.Write(ref started, 1);
                try
                {
                    binding.Recorder.StartRecording();
                }
                catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException)
                {
                    Volatile.Write(ref started, 0);
                    binding.Stopped.TrySetResult();
                    return new CaptureSwitchResult(SwitchOutcome.StartFailed, exception.Message);
                }

                Volatile.Write(ref disconnected, 0);
                return new CaptureSwitchResult(SwitchOutcome.Switched);
            }
            finally
            {
                Volatile.Write(ref switching, 0);
                if (!adopted)
                {
                    await DisposeQuietly(new RecorderBinding(endpoint.Recorder, endpoint.Device));
                }
            }
        }
        finally
        {
            switchGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        var binding = Volatile.Read(ref current);
        Detach(binding);
        await DisposeQuietly(binding);
        switchGate.Dispose();
    }

    private RecorderBinding Attach(RecorderBinding binding)
    {
        binding.Recorder.DataAvailable += OnDataAvailable;
        binding.Recorder.RecordingStopped += OnRecordingStopped;
        return binding;
    }

    private void Detach(RecorderBinding binding)
    {
        binding.Recorder.DataAvailable -= OnDataAvailable;
        binding.Recorder.RecordingStopped -= OnRecordingStopped;
    }

    private static async Task DisposeQuietly(RecorderBinding binding)
    {
        if (!binding.TryMarkDisposed())
        {
            return;
        }

        try
        {
            await binding.Recorder.DisposeAsync();
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.Runtime.InteropServices.COMException or ObjectDisposedException)
        {
            // A recorder whose device vanished can fail to tear down cleanly; there is nothing left to save.
        }

        binding.Device?.Dispose();
    }

    private void OnDataAvailable(ReadOnlySpan<byte> data)
    {
        try
        {
            Writer.AddSamples(data);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            if (Interlocked.Exchange(ref packetFailureReported, 1) == 0)
            {
                reportUnexpectedStop($"{Name} audio buffer failed", exception);
            }
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs args)
    {
        var binding = Volatile.Read(ref current);
        if (!ReferenceEquals(sender, binding.Recorder))
        {
            return;
        }

        Volatile.Write(ref started, 0);
        binding.Stopped.TrySetResult();
        if (isSessionStopping() || Volatile.Read(ref switching) != 0)
        {
            return;
        }

        Volatile.Write(ref disconnected, 1);
        onDropped(this, args.Exception);
    }

    private sealed class RecorderBinding(ICaptureRecorder recorder, IDisposable? device)
    {
        public ICaptureRecorder Recorder { get; } = recorder;

        public IDisposable? Device { get; } = device;

        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int disposed;

        public bool TryMarkDisposed() => Interlocked.Exchange(ref disposed, 1) == 0;
    }
}
