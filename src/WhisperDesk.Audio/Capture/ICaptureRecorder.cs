using NAudio.CoreAudioApi;
using NAudio.Wave;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Audio.Capture;

/// <summary>Receives one captured packet. Runs on the capture thread and must never wait on WPF.</summary>
public delegate void CaptureDataHandler(ReadOnlySpan<byte> data);

/// <summary>
/// The slice of <see cref="WasapiRecorder"/> that a capture source uses, so a source can be rebound to
/// another endpoint (and the switch/reconnect logic tested) without audio hardware.
/// </summary>
public interface ICaptureRecorder : IAsyncDisposable
{
    event CaptureDataHandler DataAvailable;

    /// <summary>Raised once when capture ends, with the sender set to this recorder.</summary>
    event EventHandler<StoppedEventArgs> RecordingStopped;

    WaveFormat WaveFormat { get; }

    void StartRecording();

    void StopRecording();
}

/// <summary>An opened capture endpoint: its recorder plus the <c>MMDevice</c> that must outlive it.</summary>
public sealed class CaptureEndpoint(ICaptureRecorder recorder, IDisposable? device)
{
    public ICaptureRecorder Recorder { get; } = recorder;

    public IDisposable? Device { get; } = device;
}

/// <summary>
/// Builds the recorder for a device-bound source. Microphone start, computer-audio start, a user
/// switch and an automatic reconnect all go through here so their builder chains cannot drift.
/// </summary>
public interface ICaptureEndpointFactory
{
    /// <summary>
    /// Opens the endpoint without starting it. <see cref="RecordingSourceKind.Microphone"/> captures the
    /// capture endpoint; <see cref="RecordingSourceKind.ComputerAudio"/> loopback-captures the render
    /// endpoint. Throws <see cref="InvalidOperationException"/>, <see cref="ArgumentException"/>,
    /// <see cref="NotSupportedException"/> or <see cref="System.Runtime.InteropServices.COMException"/>
    /// when the device cannot be opened.
    /// </summary>
    CaptureEndpoint Open(RecordingSourceKind source, string deviceId);
}

/// <summary>Reports whether an endpoint is currently usable; used to notice a dropped device returning.</summary>
public interface IAudioEndpointProbe
{
    bool IsActive(string deviceId);
}

/// <summary>The production factory: NAudio 3 <see cref="WasapiRecorderBuilder"/> chains.</summary>
public sealed class WasapiCaptureEndpointFactory : ICaptureEndpointFactory
{
    public CaptureEndpoint Open(RecordingSourceKind source, string deviceId)
    {
        using var enumerator = new MMDeviceEnumerator();
        var device = enumerator.GetDevice(deviceId);
        try
        {
            var recorder = source == RecordingSourceKind.Microphone
                ? BuildMicrophone(device)
                : BuildSystemLoopback(device);
            return new CaptureEndpoint(new WasapiCaptureRecorder(recorder), device);
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    internal static WasapiRecorder BuildMicrophone(MMDevice device) =>
        new WasapiRecorderBuilder()
            .WithDevice(device)
            .WithBufferLength(100)
            .WithMmcssThreadPriority("Audio")
            .Build();

    internal static WasapiRecorder BuildSystemLoopback(MMDevice device) =>
        new WasapiRecorderBuilder()
            .WithDevice(device)
            .WithLoopbackCapture()
            .WithPollingSync()
            .WithBufferLength(100)
            .WithMmcssThreadPriority("Audio")
            .Build();
}

public sealed class WindowsAudioEndpointProbe : IAudioEndpointProbe
{
    public bool IsActive(string deviceId)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDevice(deviceId);
            return device.State == DeviceState.Active;
        }
        catch (Exception exception) when (exception is ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }
}

/// <summary>Adapts a <see cref="WasapiRecorder"/> to <see cref="ICaptureRecorder"/>.</summary>
public sealed class WasapiCaptureRecorder : ICaptureRecorder
{
    private readonly WasapiRecorder recorder;
    private readonly CaptureDataAvailableHandler dataHandler;
    private readonly EventHandler<StoppedEventArgs> stoppedHandler;

    public WasapiCaptureRecorder(WasapiRecorder recorder)
    {
        this.recorder = recorder;
        dataHandler = (data, _, _, _) => DataAvailable?.Invoke(data);
        stoppedHandler = (_, args) => RecordingStopped?.Invoke(this, args);
        recorder.DataAvailable += dataHandler;
        recorder.RecordingStopped += stoppedHandler;
    }

    public event CaptureDataHandler? DataAvailable;

    public event EventHandler<StoppedEventArgs>? RecordingStopped;

    public WaveFormat WaveFormat => recorder.WaveFormat;

    public void StartRecording() => recorder.StartRecording();

    public void StopRecording() => recorder.StopRecording();

    public async ValueTask DisposeAsync()
    {
        recorder.DataAvailable -= dataHandler;
        recorder.RecordingStopped -= stoppedHandler;
        await recorder.DisposeAsync();
    }
}
