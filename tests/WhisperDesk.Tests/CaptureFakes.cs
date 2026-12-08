using NAudio.Wave;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Tests;

/// <summary>A recorder with no hardware: tests push packets and raise the stop event themselves.</summary>
internal sealed class FakeCaptureRecorder(WaveFormat format) : ICaptureRecorder
{
    public event CaptureDataHandler? DataAvailable;

    public event EventHandler<NAudio.Wave.StoppedEventArgs>? RecordingStopped;

    public WaveFormat WaveFormat { get; } = format;

    public bool StartCalled { get; private set; }

    public int StopCalls { get; private set; }

    public bool Disposed { get; private set; }

    public Exception? ThrowOnStart { get; set; }

    /// <summary>When false, <see cref="StopRecording"/> does not raise <c>RecordingStopped</c> (a hung stop).</summary>
    public bool RaiseStoppedOnStop { get; set; } = true;

    public void StartRecording()
    {
        if (ThrowOnStart is not null)
        {
            throw ThrowOnStart;
        }

        StartCalled = true;
    }

    public void StopRecording()
    {
        StopCalls++;
        if (RaiseStoppedOnStop)
        {
            RecordingStopped?.Invoke(this, new StoppedEventArgs());
        }
    }

    public void Push(ReadOnlySpan<byte> data) => DataAvailable?.Invoke(data);

    /// <summary>Simulates the device disappearing: the recorder stops by itself with an error.</summary>
    public void Drop(Exception? exception = null) =>
        RecordingStopped?.Invoke(this, new StoppedEventArgs(exception));

    /// <summary>Runs when the recorder is disposed (tests observe the source mid-switch).</summary>
    public Action? OnDispose { get; set; }

    public ValueTask DisposeAsync()
    {
        OnDispose?.Invoke();
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakeDevice : IDisposable
{
    public bool Disposed { get; private set; }

    public void Dispose() => Disposed = true;
}

internal sealed class FakeEndpointFactory : ICaptureEndpointFactory
{
    private readonly Dictionary<string, FakeCaptureRecorder> recorders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FakeDevice> devices = new(StringComparer.Ordinal);

    public List<(RecordingSourceKind Source, string DeviceId)> Opened { get; } = [];

    public HashSet<string> Unavailable { get; } = new(StringComparer.Ordinal);

    /// <summary>Runs inside <see cref="Open"/>, so a test can observe the state of the world at the moment of opening.</summary>
    public Action<string>? OnOpen { get; set; }

    public FakeCaptureRecorder Add(string deviceId, WaveFormat? format = null)
    {
        var recorder = new FakeCaptureRecorder(format ?? WaveFormat.CreateIeeeFloatWaveFormat(48_000, 2));
        recorders[deviceId] = recorder;
        devices[deviceId] = new FakeDevice();
        return recorder;
    }

    public FakeDevice DeviceFor(string deviceId) => devices[deviceId];

    public FakeCaptureRecorder Recorder(string deviceId) => recorders[deviceId];

    public CaptureEndpoint Open(RecordingSourceKind source, string deviceId)
    {
        Opened.Add((source, deviceId));
        OnOpen?.Invoke(deviceId);
        if (Unavailable.Contains(deviceId) || !recorders.TryGetValue(deviceId, out var recorder))
        {
            throw new InvalidOperationException($"Device {deviceId} is not available.");
        }

        return new CaptureEndpoint(recorder, devices[deviceId]);
    }
}

internal sealed class FakeEndpointProbe : IAudioEndpointProbe
{
    public HashSet<string> Active { get; } = new(StringComparer.Ordinal);

    public List<string> Probed { get; } = [];

    public bool IsActive(string deviceId)
    {
        Probed.Add(deviceId);
        return Active.Contains(deviceId);
    }
}
