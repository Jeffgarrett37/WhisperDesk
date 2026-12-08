using NAudio.Wave;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Audio.Monitoring;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Tests;

/// <summary>
/// A monitor with no audio: records what the view model asked of it, in order, into a shared event log so
/// a test can prove the monitor was stopped before a recording opened its captures.
/// </summary>
internal sealed class FakeInputLevelMonitor(List<string>? events = null) : IInputLevelMonitor
{
    private readonly List<string> log = events ?? [];

    public List<InputMonitorTarget?> Targets { get; } = [];

    public int StopCalls { get; private set; }

    public InputLevels Levels { get; set; } = InputLevels.Silent;

    public bool IsRunning { get; private set; }

    /// <summary>When set, <see cref="StopAsync"/> does not finish until a test completes it (a slow-closing device).</summary>
    public TaskCompletionSource? StopGate { get; set; }

    /// <summary>When set, <see cref="StopAsync"/> throws it, as a device that fails to close would.</summary>
    public Exception? StopFailure { get; set; }

    public void SetTarget(InputMonitorTarget? target)
    {
        Targets.Add(target);
        IsRunning = target is not null;
        log.Add(target is null ? "monitor:target-null" : "monitor:target");
    }

    public async Task StopAsync()
    {
        StopCalls++;
        log.Add("monitor:stop-begin");
        if (StopGate is not null)
        {
            await StopGate.Task;
        }

        IsRunning = false;
        log.Add("monitor:stop-end");
        if (StopFailure is not null)
        {
            throw StopFailure;
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FakeProcessLoopbackFactory : IProcessLoopbackFactory
{
    public Dictionary<int, FakeCaptureRecorder> Recorders { get; } = [];

    public List<int> Opened { get; } = [];

    public FakeCaptureRecorder Add(int processId, WaveFormat? format = null)
    {
        var recorder = new FakeCaptureRecorder(format ?? WaveFormat.CreateIeeeFloatWaveFormat(48_000, 2));
        Recorders[processId] = recorder;
        return recorder;
    }

    public Task<CaptureEndpoint> OpenAsync(int processId, CancellationToken cancellationToken = default)
    {
        Opened.Add(processId);
        return Recorders.TryGetValue(processId, out var recorder)
            ? Task.FromResult(new CaptureEndpoint(recorder, null))
            : throw new InvalidOperationException($"Process {processId} has no audio session.");
    }
}

/// <summary>A TimeProvider whose clock only moves when a test advances it.</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private long ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => ticks;

    public void Advance(TimeSpan by) => ticks += by.Ticks;
}

/// <summary>Collects log messages so a test can count how often something was reported.</summary>
internal sealed class ListLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
{
    public List<(Microsoft.Extensions.Logging.LogLevel Level, string Message)> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

    public void Log<TState>(
        Microsoft.Extensions.Logging.LogLevel logLevel,
        Microsoft.Extensions.Logging.EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        lock (Entries)
        {
            Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}
