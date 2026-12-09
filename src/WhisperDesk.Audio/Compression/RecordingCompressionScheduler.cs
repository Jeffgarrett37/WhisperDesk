using Microsoft.Extensions.Logging;

namespace WhisperDesk.Audio.Compression;

public interface IRecordingCompressionScheduler : IAsyncDisposable
{
    /// <summary>Raised on a background thread when a recording's metadata starts naming a FLAC file.</summary>
    event EventHandler<RecordingFilesChangedEventArgs>? RecordingFilesChanged;

    /// <summary>Raised on a background thread when <see cref="StatusText"/> changes.</summary>
    event EventHandler? StatusChanged;

    /// <summary>The last run's result in plain words, for Settings.</summary>
    string StatusText { get; }

    /// <summary>Begins the background loop: one pass as soon as the application is idle, then one every six hours. A second call is ignored.</summary>
    void Start(ICompressionHost host);

    /// <summary>Asks for a pass soon (for example when the setting was just switched on) instead of waiting out the interval.</summary>
    void RequestRun();

    /// <summary>Cancels any pass in progress (leaving files consistent) and ends the loop.</summary>
    Task StopAsync();
}

/// <inheritdoc />
public sealed class RecordingCompressionScheduler : IRecordingCompressionScheduler
{
    public const string IdleStatusText = "Runs in the background at startup and every 6 hours, only while WhisperDesk is idle.";

    private readonly IRecordingCompressionService service;
    private readonly ILogger<RecordingCompressionScheduler> logger;
    private readonly TimeSpan interval;
    private readonly TimeSpan idlePoll;
    private readonly SemaphoreSlim wake = new(0, 1);
    private readonly CancellationTokenSource stop = new();
    private Task? loop;
    private string statusText = IdleStatusText;

    public RecordingCompressionScheduler(
        IRecordingCompressionService service,
        ILogger<RecordingCompressionScheduler> logger,
        TimeSpan? interval = null,
        TimeSpan? idlePoll = null)
    {
        this.service = service;
        this.logger = logger;
        this.interval = interval ?? TimeSpan.FromHours(6);
        this.idlePoll = idlePoll ?? TimeSpan.FromSeconds(15);
        service.RecordingFilesChanged += OnServiceFilesChanged;
    }

    public event EventHandler<RecordingFilesChangedEventArgs>? RecordingFilesChanged;

    public event EventHandler? StatusChanged;

    public string StatusText
    {
        get => Volatile.Read(ref statusText);
        private set
        {
            if (!string.Equals(Volatile.Read(ref statusText), value, StringComparison.Ordinal))
            {
                Volatile.Write(ref statusText, value);
                StatusChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public void Start(ICompressionHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (Interlocked.CompareExchange(ref loop, Task.CompletedTask, null) is not null)
        {
            return;
        }

        // The loop observes and logs its own exceptions, and StopAsync awaits it.
        loop = Task.Run(() => LoopAsync(host, stop.Token));
    }

    public void RequestRun()
    {
        try
        {
            wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // A wake-up is already pending.
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public async Task StopAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        var running = loop;
        if (running is not null)
        {
            await running.ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        service.RecordingFilesChanged -= OnServiceFilesChanged;
        stop.Dispose();
        wake.Dispose();
    }

    private void OnServiceFilesChanged(object? sender, RecordingFilesChangedEventArgs e) =>
        RecordingFilesChanged?.Invoke(this, e);

    private async Task LoopAsync(ICompressionHost host, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var interrupted = false;
                if (host.IsEnabled)
                {
                    while (!host.IsIdle)
                    {
                        await Task.Delay(idlePoll, cancellationToken).ConfigureAwait(false);
                    }

                    var result = await service.RunAsync(host.OlderThanDays, host, cancellationToken).ConfigureAwait(false);
                    interrupted = result.Interrupted;
                    StatusText = result.Interrupted && result.FilesCompressed == 0 && result.FilesFailed == 0
                        ? IdleStatusText
                        : result.Describe();
                }
                else
                {
                    StatusText = "Turned off.";
                }

                if (interrupted)
                {
                    // Busy again before it could finish: try again as soon as the application is idle.
                    await Task.Delay(idlePoll, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                await wake.WaitAsync(interval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down; any pass in flight rolled itself back.
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The recording compression loop stopped unexpectedly");
            StatusText = "Compression stopped after an unexpected error; see the log.";
        }
    }
}
