using System.Globalization;
using Microsoft.Extensions.Logging;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.Services;

/// <summary>Where a recording stands in the batch transcription queue.</summary>
public enum QueueItemState
{
    Queued,
    Transcribing,
    Done,
    Failed,
}

/// <summary>One recording's place in the queue, as the library row shows it.</summary>
public sealed record QueueItemSnapshot(QueueItemState State, double? Fraction);

/// <summary>What <see cref="TranscriptionQueueService.Enqueue"/> did: how many were queued and skipped, or why it refused to start.</summary>
public sealed record QueueEnqueueResult(int Added, int Skipped, string? RefusalMessage)
{
    public bool IsRefused => RefusalMessage is not null;
}

/// <summary>A queued run ended (Done or Failed). <see cref="Transcript"/> is the saved result, or null on a failure.</summary>
public sealed class QueueItemFinishedEventArgs(
    RecordingCatalogItem recording,
    QueueItemState state,
    Transcript? transcript,
    string? message) : EventArgs
{
    public RecordingCatalogItem Recording { get; } = recording;

    public QueueItemState State { get; } = state;

    public Transcript? Transcript { get; } = transcript;

    public string? Message { get; } = message;
}

/// <summary>
/// An in-memory queue that transcribes recordings one at a time, in the background, with the same
/// pipeline a transcription started from the open recording uses (<see cref="ITranscriptionJobRunner"/>).
/// Rules it enforces itself:
/// <list type="bullet">
/// <item>Only one item ever runs; items run in the order they were queued.</item>
/// <item>Only completed recordings are queued (never one that is recording or was interrupted).</item>
/// <item>It refuses to queue anything when the default model is not installed.</item>
/// <item>An item never starts while <see cref="IsBlocked"/> says capture or another transcription is running, or while paused for a recording.</item>
/// <item>Cancelling a run saves nothing, so a transcript stored earlier is preserved.</item>
/// </list>
/// All entry points are meant to be called from the UI thread; continuations then return to it, so the
/// events fire there too. Nothing is persisted: a restart starts with an empty queue.
/// </summary>
public sealed class TranscriptionQueueService(
    ITranscriptionJobRunner runner,
    IModelManager modelManager,
    ILogger<TranscriptionQueueService> logger) : IDisposable
{
    private sealed class Item(RecordingCatalogItem recording)
    {
        public RecordingCatalogItem Recording { get; } = recording;

        public string Id => Recording.Metadata.Id;

        public QueueItemState State { get; set; } = QueueItemState.Queued;

        public double? Fraction { get; set; }

        public bool RequeueRequested { get; set; }
    }

    private readonly object gate = new();
    private readonly LinkedList<Item> pending = new();
    private readonly Dictionary<string, Item> finished = new(StringComparer.Ordinal);
    private Item? running;
    private CancellationTokenSource? runCancellation;
    private Task runTask = Task.CompletedTask;
    private bool pausedForRecording;
    private bool stopped;
    private bool wasCancelled;
    private int batchTotal;
    private int batchFinished;
    private int doneCount;
    private int failedCount;

    /// <summary>The model, language and engine options for the next run, read fresh for every item (the Settings defaults).</summary>
    public Func<TranscriptionJobOptions>? OptionsProvider { get; set; }

    /// <summary>True while an item must not start: capture is active, or the user's own transcription is running.</summary>
    public Func<bool>? IsBlocked { get; set; }

    /// <summary>The queue changed in any way the UI shows (membership, state, progress, pause).</summary>
    public event EventHandler? Changed;

    /// <summary>An item ended as Done or Failed.</summary>
    public event EventHandler<QueueItemFinishedEventArgs>? ItemFinished;

    /// <summary>There is queued or running work (including while paused). The compression scheduler treats this as busy.</summary>
    public bool IsActive
    {
        get
        {
            lock (gate)
            {
                return running is not null || pending.Count > 0;
            }
        }
    }

    /// <summary>An item is being transcribed right now.</summary>
    public bool IsTranscribing
    {
        get
        {
            lock (gate)
            {
                return running is not null;
            }
        }
    }

    /// <summary>The queue is paused so a recording can run.</summary>
    public bool IsPaused
    {
        get
        {
            lock (gate)
            {
                return pausedForRecording;
            }
        }
    }

    /// <summary>The id of the recording being transcribed now, or null.</summary>
    public string? RunningRecordingId
    {
        get
        {
            lock (gate)
            {
                return running?.Id;
            }
        }
    }

    /// <summary>Queued recording ids in run order (the running one is not included).</summary>
    public IReadOnlyList<string> PendingIds
    {
        get
        {
            lock (gate)
            {
                return pending.Select(item => item.Id).ToList();
            }
        }
    }

    /// <summary>"Transcribing 2 of 7", "Paused while recording · 5 waiting", or the last batch's outcome; empty when there is nothing to say.</summary>
    public string StatusText
    {
        get
        {
            lock (gate)
            {
                if (running is not null)
                {
                    return string.Create(CultureInfo.InvariantCulture, $"Transcribing {batchFinished + 1} of {batchTotal}");
                }

                if (pending.Count > 0)
                {
                    return pausedForRecording
                        ? string.Create(CultureInfo.InvariantCulture, $"Paused while recording · {pending.Count} waiting")
                        : string.Create(CultureInfo.InvariantCulture, $"Waiting to start · {pending.Count} queued");
                }

                if (batchTotal == 0 && doneCount == 0 && failedCount == 0)
                {
                    return string.Empty;
                }

                var outcome = wasCancelled ? "Queue cancelled" : "Queue finished";
                var text = string.Create(CultureInfo.InvariantCulture, $"{outcome} · {doneCount} done");
                return failedCount > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"{text}, {failedCount} failed")
                    : text;
            }
        }
    }

    /// <summary>The state and progress of every recording the queue knows about this batch (queued, running, done, failed).</summary>
    public IReadOnlyDictionary<string, QueueItemSnapshot> Snapshot()
    {
        lock (gate)
        {
            var result = new Dictionary<string, QueueItemSnapshot>(StringComparer.Ordinal);
            foreach (var (id, item) in finished)
            {
                result[id] = new QueueItemSnapshot(item.State, null);
            }

            foreach (var item in pending)
            {
                result[item.Id] = new QueueItemSnapshot(QueueItemState.Queued, null);
            }

            if (running is not null)
            {
                result[running.Id] = new QueueItemSnapshot(QueueItemState.Transcribing, running.Fraction);
            }

            return result;
        }
    }

    /// <summary>
    /// Adds recordings to the end of the queue and starts it if it is idle. Recordings that are not
    /// completed, or are already queued or running, are skipped. Nothing is queued, and the reason is
    /// returned, when the default model is not installed.
    /// </summary>
    public QueueEnqueueResult Enqueue(IEnumerable<RecordingCatalogItem> recordings)
    {
        ArgumentNullException.ThrowIfNull(recordings);
        if (OptionsProvider?.Invoke() is not { } options)
        {
            return new QueueEnqueueResult(0, 0, "Transcription is not available right now.");
        }

        if (!modelManager.IsInstalled(options.Model))
        {
            var name = modelManager.GetModels().FirstOrDefault(model => model.Model == options.Model)?.DisplayName ?? options.Model.ToString();
            return new QueueEnqueueResult(
                0,
                0,
                $"The default model ({name}) is not installed. Download it in Settings → Models, then try again.");
        }

        var added = 0;
        var skipped = 0;
        lock (gate)
        {
            if (stopped)
            {
                return new QueueEnqueueResult(0, 0, "WhisperDesk is shutting down.");
            }

            if (running is null && pending.Count == 0)
            {
                // A new batch: forget the last one's Done/Failed marks and counts.
                finished.Clear();
                batchTotal = 0;
                batchFinished = 0;
                doneCount = 0;
                failedCount = 0;
                wasCancelled = false;
            }

            foreach (var recording in recordings)
            {
                var id = recording.Metadata.Id;
                if (recording.Metadata.State != RecordingState.Completed ||
                    running?.Id == id ||
                    pending.Any(item => string.Equals(item.Id, id, StringComparison.Ordinal)))
                {
                    skipped++;
                    continue;
                }

                if (finished.Remove(id, out var previous))
                {
                    // Queued again within this batch: take its earlier outcome back out of the counts.
                    batchTotal--;
                    batchFinished--;
                    if (previous.State == QueueItemState.Done)
                    {
                        doneCount--;
                    }
                    else
                    {
                        failedCount--;
                    }
                }

                pending.AddLast(new Item(recording));
                batchTotal++;
                added++;
            }
        }

        RaiseChanged();
        TryStartNext();
        return new QueueEnqueueResult(added, skipped, null);
    }

    /// <summary>Cancels the running item (its stored transcript is untouched) and drops everything still waiting.</summary>
    public void CancelAll()
    {
        CancellationTokenSource? toCancel = null;
        lock (gate)
        {
            if (running is null && pending.Count == 0)
            {
                return;
            }

            wasCancelled = true;
            pending.Clear();
            if (running is not null)
            {
                running.RequeueRequested = false;
                toCancel = runCancellation;
            }
        }

        SafeCancel(toCancel);
        RaiseChanged();
    }

    /// <summary>
    /// Recording wins: pauses the queue, and cancels the running item (nothing is saved, so its previous
    /// transcript stays) and puts it back at the front. Completes once that item has actually stopped, so
    /// the caller can start capturing with no Whisper run left. <see cref="Resume"/> undoes the pause.
    /// </summary>
    public async Task PauseForRecordingAsync()
    {
        CancellationTokenSource? toCancel = null;
        Task toAwait;
        lock (gate)
        {
            pausedForRecording = true;
            if (running is not null)
            {
                running.RequeueRequested = true;
                toCancel = runCancellation;
            }

            toAwait = runTask;
        }

        SafeCancel(toCancel);
        RaiseChanged();
        await toAwait.ConfigureAwait(true);

        // A cancelled speaker-diarization chunk can outlive the item's task (it is abandoned, not
        // interrupted). Capture must not start until that native work has really finished.
        await WhisperDesk.Transcription.Speakers.CancellableSpeakerDiarization.WhenAbandonedWorkSettledAsync().ConfigureAwait(true);
    }

    /// <summary>Ends the pause (after a recording is finalized) and carries on with the queue.</summary>
    public void Resume()
    {
        lock (gate)
        {
            if (!pausedForRecording)
            {
                return;
            }

            pausedForRecording = false;
        }

        RaiseChanged();
        TryStartNext();
    }

    /// <summary>Re-checks whether the next item can start, after something that was blocking it ended.</summary>
    public void Kick() => TryStartNext();

    /// <summary>Forgets the last finished batch's summary and Done/Failed marks. Does nothing while work is queued.</summary>
    public void ClearFinished()
    {
        lock (gate)
        {
            if (running is not null || pending.Count > 0)
            {
                return;
            }

            finished.Clear();
            batchTotal = 0;
            batchFinished = 0;
            doneCount = 0;
            failedCount = 0;
            wasCancelled = false;
        }

        RaiseChanged();
    }

    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Application shutdown: drops the queue, cancels the running item and waits (briefly) for it to stop.</summary>
    public async Task StopAsync()
    {
        CancellationTokenSource? toCancel;
        Task toAwait;
        lock (gate)
        {
            stopped = true;
            pending.Clear();
            if (running is not null)
            {
                running.RequeueRequested = false;
            }

            toCancel = runCancellation;
            toAwait = runTask;
        }

        SafeCancel(toCancel);
        // Bounded: the app must still exit if native inference is slow to notice the cancellation.
        await Task.WhenAny(toAwait, Task.Delay(StopTimeout)).ConfigureAwait(true);
    }

    /// <summary>Completes when no item is running and none is about to start (queued items may remain while paused or blocked). For tests and shutdown.</summary>
    public async Task WhenIdleAsync()
    {
        while (true)
        {
            Task snapshot;
            lock (gate)
            {
                snapshot = runTask;
            }

            await snapshot.ConfigureAwait(true);
            lock (gate)
            {
                // A finishing item starts its successor before its own task completes, so an unchanged
                // task means nothing else was started.
                if (ReferenceEquals(snapshot, runTask))
                {
                    return;
                }
            }
        }
    }

    public void Dispose()
    {
        CancellationTokenSource? toCancel;
        lock (gate)
        {
            stopped = true;
            pending.Clear();
            toCancel = runCancellation;
        }

        SafeCancel(toCancel);
        GC.SuppressFinalize(this);
    }

    private void TryStartNext()
    {
        TranscriptionJobOptions? options;
        lock (gate)
        {
            if (stopped || running is not null || pausedForRecording || pending.Count == 0)
            {
                return;
            }
        }

        // Evaluated outside the lock: they read view-model state and must not run under it.
        if (IsBlocked?.Invoke() == true)
        {
            return;
        }

        options = OptionsProvider?.Invoke();
        lock (gate)
        {
            if (stopped || running is not null || pausedForRecording || pending.Count == 0)
            {
                return;
            }

            if (options is null)
            {
                return;
            }

            var item = pending.First!.Value;
            pending.RemoveFirst();
            item.State = QueueItemState.Transcribing;
            item.Fraction = null;
            item.RequeueRequested = false;
            running = item;
            runCancellation = new CancellationTokenSource();

            // The task yields first, so this call returns before any of the run executes.
            runTask = RunItemAsync(item, options, runCancellation);
        }

        RaiseChanged();
    }

    private async Task RunItemAsync(Item item, TranscriptionJobOptions options, CancellationTokenSource cancellation)
    {
        await Task.Yield();

        var outcome = QueueItemState.Failed;
        Transcript? transcript = null;
        string? message = null;
        var canceled = false;
        try
        {
            if (!modelManager.IsInstalled(options.Model))
            {
                message = "The default model is not installed.";
            }
            else
            {
                var progress = new Progress<TranscriptionProgress>(value => OnProgress(item, value));
                var result = await runner.RunAsync(item.Recording, options, progress, cancellation.Token);
                transcript = result.Transcript;
                if (transcript.Status == TranscriptStatus.Complete)
                {
                    outcome = QueueItemState.Done;
                }
                else
                {
                    message = transcript.Errors.Count > 0 ? string.Join(" ", transcript.Errors) : "The transcript is only partial.";
                }
            }
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }
        catch (Exception exception)
        {
            // The recording id and the error only: never transcript text.
            logger.LogError(exception, "Queued transcription failed for recording {RecordingId}", item.Id);
            message = exception.Message;
        }

        QueueItemFinishedEventArgs? finishedArgs = null;
        lock (gate)
        {
            running = null;
            runCancellation = null;
            item.Fraction = null;
            if (canceled)
            {
                if (item.RequeueRequested && !stopped)
                {
                    item.State = QueueItemState.Queued;
                    pending.AddFirst(item);
                }
            }
            else
            {
                item.State = outcome;
                finished[item.Id] = item;
                batchFinished++;
                if (outcome == QueueItemState.Done)
                {
                    doneCount++;
                }
                else
                {
                    failedCount++;
                }

                finishedArgs = new QueueItemFinishedEventArgs(item.Recording, outcome, transcript, message);
            }

            item.RequeueRequested = false;
        }

        cancellation.Dispose();
        RaiseChanged();
        if (finishedArgs is not null)
        {
            try
            {
                ItemFinished?.Invoke(this, finishedArgs);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Handling the finished queued transcription of {RecordingId} failed", item.Id);
            }
        }

        TryStartNext();
    }

    private void OnProgress(Item item, TranscriptionProgress value)
    {
        lock (gate)
        {
            if (item.State != QueueItemState.Transcribing)
            {
                return;
            }

            item.Fraction = value.Fraction;
        }

        RaiseChanged();
    }

    /// <summary>Cancels a run token that may have been disposed by the run finishing a moment earlier.</summary>
    private static void SafeCancel(CancellationTokenSource? cancellation)
    {
        try
        {
            cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The run already ended; there is nothing left to cancel.
        }
    }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Handling a transcription queue change failed");
        }
    }
}
