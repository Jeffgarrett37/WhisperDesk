using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Audio.Capture;

internal enum CaptureSourceKind
{
    Microphone,
    Computer,
}

internal sealed class CaptureSource : IAsyncDisposable
{
    private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Action<string, Exception?> reportUnexpectedStop;
    private readonly Func<bool> isSessionStopping;
    private readonly IDisposable? endpoint;
    private int packetFailureReported;
    private int started;

    public CaptureSource(
        CaptureSourceKind kind,
        string name,
        WasapiRecorder recorder,
        RealtimeSourceWriter writer,
        IDisposable? endpoint,
        Func<bool> isSessionStopping,
        Action<string, Exception?> reportUnexpectedStop)
    {
        Kind = kind;
        Name = name;
        Recorder = recorder;
        Writer = writer;
        this.endpoint = endpoint;
        this.isSessionStopping = isSessionStopping;
        this.reportUnexpectedStop = reportUnexpectedStop;

        Recorder.DataAvailable += OnDataAvailable;
        Recorder.RecordingStopped += OnRecordingStopped;
    }

    public CaptureSourceKind Kind { get; }

    public string Name { get; }

    public WasapiRecorder Recorder { get; }

    public RealtimeSourceWriter Writer { get; }

    public bool Started => Volatile.Read(ref started) != 0;

    public void ArmTimeline() => Writer.Start();

    public bool TryStart()
    {
        Volatile.Write(ref started, 1);
        try
        {
            Recorder.StartRecording();
            return Started;
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            Volatile.Write(ref started, 0);
            stopped.TrySetResult();
            reportUnexpectedStop($"{Name} could not start", exception);
            return false;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (!Started || stopped.Task.IsCompleted)
        {
            return;
        }

        try
        {
            Recorder.StopRecording();
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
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

    public async ValueTask DisposeAsync()
    {
        Recorder.DataAvailable -= OnDataAvailable;
        Recorder.RecordingStopped -= OnRecordingStopped;
        await Recorder.DisposeAsync();
        endpoint?.Dispose();
    }

    private void OnDataAvailable(ReadOnlySpan<byte> data, AudioClientBufferFlags flags, long devicePosition, long qpcPosition)
    {
        _ = flags;
        _ = devicePosition;
        _ = qpcPosition;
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
        Volatile.Write(ref started, 0);
        stopped.TrySetResult();
        if (!isSessionStopping())
        {
            reportUnexpectedStop($"{Name} stopped unexpectedly", args.Exception);
        }
    }
}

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

    public float MicrophoneLevel => Sources.FirstOrDefault(source => source.Kind == CaptureSourceKind.Microphone)?.Writer.Level ?? 0f;

    public float ComputerLevel => Sources.FirstOrDefault(source => source.Kind == CaptureSourceKind.Computer)?.Writer.Level ?? 0f;

    public bool MicrophoneActive => Sources.Any(source => source.Kind == CaptureSourceKind.Microphone && source.Started);

    public bool ComputerActive => Sources.Any(source => source.Kind == CaptureSourceKind.Computer && source.Started);

    public void AddIssue(string message) => issues.Enqueue(message);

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
