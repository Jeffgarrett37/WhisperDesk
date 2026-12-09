using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.App.Services;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Audio.Compression;
using WhisperDesk.Audio.Devices;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Tests;

/// <summary>
/// A job runner whose runs the test controls: each run waits (while <see cref="Gated"/>) until the test
/// releases it or the queue cancels it, and the runner records what ran, in what order, and how many ran at once.
/// </summary>
internal sealed class ControllableJobRunner : ITranscriptionJobRunner
{
    private readonly object gate = new();
    private readonly Dictionary<string, TaskCompletionSource> gates = new(StringComparer.Ordinal);
    private int concurrent;

    /// <summary>When true a run waits for <see cref="Release"/> or cancellation; when false it completes at once.</summary>
    public bool Gated { get; set; }

    public List<string> Started { get; } = [];

    public int MaxConcurrent { get; private set; }

    public TranscriptStatus ResultStatus { get; set; } = TranscriptStatus.Complete;

    public HashSet<string> FailFor { get; } = new(StringComparer.Ordinal);

    public async Task<TranscriptionJobResult> RunAsync(
        RecordingCatalogItem recording,
        TranscriptionJobOptions options,
        IProgress<TranscriptionProgress>? progress,
        CancellationToken cancellationToken)
    {
        var id = recording.Metadata.Id;
        TaskCompletionSource? mine = null;
        lock (gate)
        {
            Started.Add(id);
            concurrent++;
            MaxConcurrent = Math.Max(MaxConcurrent, concurrent);
            if (Gated)
            {
                mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                gates[id] = mine;
            }
        }

        try
        {
            if (mine is not null)
            {
                await using var registration = cancellationToken.Register(() => mine.TrySetCanceled(cancellationToken));
                await mine.Task;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (FailFor.Contains(id))
            {
                throw new InvalidOperationException("boom");
            }

            progress?.Report(new TranscriptionProgress(1, 1, TranscriptSource.You, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Transcribing"));
            var transcript = new Transcript
            {
                RecordingId = id,
                GeneratedAt = DateTimeOffset.Now,
                Model = options.Model,
                Language = options.Language,
                DurationMs = 1_000,
                Status = ResultStatus,
                Segments =
                [
                    new TranscriptSegment
                    {
                        Id = "queued-seg",
                        Source = TranscriptSource.You,
                        Start = TimeSpan.Zero,
                        End = TimeSpan.FromSeconds(1),
                        OriginalText = "Queued text",
                        Text = "Queued text",
                    },
                ],
            };
            return new TranscriptionJobResult(transcript, false, false);
        }
        finally
        {
            lock (gate)
            {
                concurrent--;
            }
        }
    }

    /// <summary>Lets the run in flight for <paramref name="id"/> finish.</summary>
    public void Release(string id)
    {
        lock (gate)
        {
            if (gates.TryGetValue(id, out var source))
            {
                source.TrySetResult();
            }
        }
    }

    /// <summary>Stops gating: every run in flight finishes and later runs complete immediately.</summary>
    public void ReleaseAll()
    {
        lock (gate)
        {
            Gated = false;
            foreach (var source in gates.Values)
            {
                source.TrySetResult();
            }
        }
    }
}

/// <summary>An engine that never finishes on its own and honors cancellation, like real inference stopped between chunks.</summary>
internal sealed class WaitingTranscriptionEngine : ITranscriptionEngine
{
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Started => started.Task;

    public async Task<Transcript> TranscribeAsync(
        TranscriptionRequest request,
        IProgress<TranscriptionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        started.TrySetResult();
        await Task.Delay(Timeout.Infinite, cancellationToken);
        throw new InvalidOperationException("Unreachable.");
    }
}

public sealed class TranscriptionQueueServiceTests
{
    private static RecordingCatalogItem Item(string directory, string id, RecordingState state = RecordingState.Completed) =>
        new(
            Path.Combine(directory, id),
            new RecordingMetadata
            {
                Id = id,
                CreatedAt = DateTimeOffset.Now,
                State = state,
                DurationMs = 1_000,
                MixFile = "mix.wav",
                Microphone = new MicrophoneMetadata { Enabled = true, File = "mic.wav" },
                ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
            });

    private static TranscriptionQueueService CreateQueue(
        ITranscriptionJobRunner runner,
        IModelManager? modelManager = null) =>
        new(runner, modelManager ?? new StubModelManager(), NullLogger<TranscriptionQueueService>.Instance)
        {
            OptionsProvider = () => new TranscriptionJobOptions(TranscriptionModel.SmallEn, "auto"),
        };

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task Items_RunOneAtATime_InTheOrderTheyWereQueued()
    {
        using var temporary = new TemporaryDirectory();
        var runner = new ControllableJobRunner();
        using var queue = CreateQueue(runner);
        var items = Enumerable.Range(0, 4).Select(index => Item(temporary.Path, ((char)(97 + index)).ToString())).ToList();

        var result = queue.Enqueue(items);
        await queue.WhenIdleAsync();

        Assert.Equal(4, result.Added);
        Assert.Equal(["a", "b", "c", "d"], runner.Started);
        Assert.Equal(1, runner.MaxConcurrent);
        Assert.False(queue.IsActive);
        Assert.Equal("Queue finished · 4 done", queue.StatusText);
    }

    [Fact]
    public async Task Enqueue_SkipsRecordingsThatAreNotCompleted_AndDuplicates()
    {
        using var temporary = new TemporaryDirectory();
        var runner = new ControllableJobRunner { Gated = true };
        using var queue = CreateQueue(runner);
        var good = Item(temporary.Path, "good");
        var result = queue.Enqueue(
        [
            good,
            Item(temporary.Path, "still-recording", RecordingState.Recording),
            Item(temporary.Path, "interrupted", RecordingState.Idle),
            Item(temporary.Path, "failed-recording", RecordingState.Error),
            Item(temporary.Path, "stopping", RecordingState.Stopping),
            good,
        ]);

        Assert.Equal(1, result.Added);
        Assert.Equal(5, result.Skipped);
        await WaitForAsync(() => runner.Started.Count == 1);
        Assert.Equal(["good"], runner.Started);

        // Already running: skipped again.
        Assert.Equal(1, queue.Enqueue([good]).Skipped);
        runner.ReleaseAll();
        await queue.WhenIdleAsync();
    }

    [Fact]
    public async Task Status_MovesFromQueuedToTranscribingToDone_AndFailuresAreMarkedFailed()
    {
        using var temporary = new TemporaryDirectory();
        var runner = new ControllableJobRunner { Gated = true };
        runner.FailFor.Add("bad");
        using var queue = CreateQueue(runner);
        var finished = new List<QueueItemFinishedEventArgs>();
        queue.ItemFinished += (_, args) => finished.Add(args);

        queue.Enqueue([Item(temporary.Path, "one"), Item(temporary.Path, "bad"), Item(temporary.Path, "three")]);

        await WaitForAsync(() => queue.RunningRecordingId == "one");
        var snapshot = queue.Snapshot();
        Assert.Equal(QueueItemState.Transcribing, snapshot["one"].State);
        Assert.Equal(QueueItemState.Queued, snapshot["bad"].State);
        Assert.Equal(QueueItemState.Queued, snapshot["three"].State);
        Assert.Equal("Transcribing 1 of 3", queue.StatusText);

        runner.Release("one");
        await WaitForAsync(() => queue.RunningRecordingId == "bad");
        Assert.Equal(QueueItemState.Done, queue.Snapshot()["one"].State);
        Assert.Equal("Transcribing 2 of 3", queue.StatusText);

        runner.Release("bad");
        await WaitForAsync(() => queue.RunningRecordingId == "three");
        Assert.Equal(QueueItemState.Failed, queue.Snapshot()["bad"].State);

        runner.Release("three");
        await queue.WhenIdleAsync();

        Assert.Equal([QueueItemState.Done, QueueItemState.Failed, QueueItemState.Done], finished.Select(args => args.State));
        Assert.NotNull(finished[0].Transcript);
        Assert.Null(finished[1].Transcript);
        Assert.Equal("Queue finished · 2 done, 1 failed", queue.StatusText);
    }

    [Fact]
    public async Task APartialTranscript_IsMarkedFailed_ButStillReported()
    {
        using var temporary = new TemporaryDirectory();
        var runner = new ControllableJobRunner { ResultStatus = TranscriptStatus.Partial };
        using var queue = CreateQueue(runner);
        QueueItemFinishedEventArgs? seen = null;
        queue.ItemFinished += (_, args) => seen = args;

        queue.Enqueue([Item(temporary.Path, "p")]);
        await queue.WhenIdleAsync();

        Assert.Equal(QueueItemState.Failed, seen!.State);
        Assert.Equal(TranscriptStatus.Partial, seen.Transcript!.Status);
    }

    [Fact]
    public async Task CancelQueue_StopsTheRunningItem_DropsTheRest_AndKeepsTheStoredTranscript()
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();
        var directory = Path.Combine(temporary.Path, "rec");
        Directory.CreateDirectory(directory);
        var stored = new Transcript
        {
            RecordingId = "rec",
            GeneratedAt = DateTimeOffset.Now,
            Model = TranscriptionModel.SmallEn,
            Language = "en",
            DurationMs = 1_000,
            Status = TranscriptStatus.Complete,
            Segments =
            [
                new TranscriptSegment
                {
                    Id = "kept",
                    Source = TranscriptSource.You,
                    Start = TimeSpan.Zero,
                    End = TimeSpan.FromSeconds(1),
                    OriginalText = "Keep me",
                    Text = "Keep me",
                },
            ],
        };
        await repository.SaveAsync(directory, stored);
        var engine = new WaitingTranscriptionEngine();
        var runner = new TranscriptionJobRunner(engine, repository, new StubSpeakerModelManager(), new StubSpeechModelManager());
        using var queue = CreateQueue(runner);
        var recording = new RecordingCatalogItem(
            directory,
            new RecordingMetadata
            {
                Id = "rec",
                CreatedAt = DateTimeOffset.Now,
                State = RecordingState.Completed,
                DurationMs = 1_000,
                MixFile = "mix.wav",
                Microphone = new MicrophoneMetadata { Enabled = true, File = "mic.wav" },
                ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
            });

        queue.Enqueue([recording, Item(temporary.Path, "later")]);
        await engine.Started;
        queue.CancelAll();
        await queue.WhenIdleAsync();

        Assert.False(queue.IsActive);
        Assert.Empty(queue.PendingIds);
        Assert.Equal("Queue cancelled · 0 done", queue.StatusText);
        var reloaded = await repository.TryLoadAsync(directory);
        Assert.Equal("Keep me", Assert.Single(reloaded!.Segments).Text);
        Assert.Equal(TranscriptStatus.Complete, reloaded.Status);
        Assert.Empty(queue.Snapshot());
    }

    [Fact]
    public async Task PauseForRecording_StopsTheRunningItem_RequeuesItAtTheFront_AndResumeRunsItFirst()
    {
        using var temporary = new TemporaryDirectory();
        var runner = new ControllableJobRunner { Gated = true };
        using var queue = CreateQueue(runner);
        queue.Enqueue([Item(temporary.Path, "first"), Item(temporary.Path, "second"), Item(temporary.Path, "third")]);
        await WaitForAsync(() => queue.RunningRecordingId == "first");

        await queue.PauseForRecordingAsync();

        Assert.True(queue.IsPaused);
        Assert.Null(queue.RunningRecordingId);
        Assert.Equal(["first", "second", "third"], queue.PendingIds);
        Assert.Equal(QueueItemState.Queued, queue.Snapshot()["first"].State);
        Assert.Equal("Paused while recording · 3 waiting", queue.StatusText);
        Assert.Equal(["first"], runner.Started);

        queue.Resume();
        await WaitForAsync(() => runner.Started.Count == 2);

        Assert.Equal(["first", "first"], runner.Started);
        Assert.Equal("first", queue.RunningRecordingId);
        runner.ReleaseAll();
        await queue.WhenIdleAsync();
        Assert.Equal(["first", "first", "second", "third"], runner.Started);
        Assert.Equal(1, runner.MaxConcurrent);
    }

    [Fact]
    public async Task APausedQueue_StartsNothingNew_UntilResumed()
    {
        using var temporary = new TemporaryDirectory();
        var runner = new ControllableJobRunner();
        using var queue = CreateQueue(runner);

        await queue.PauseForRecordingAsync();
        queue.Enqueue([Item(temporary.Path, "x")]);
        queue.Kick();
        await queue.WhenIdleAsync();

        Assert.Empty(runner.Started);
        Assert.True(queue.IsActive);

        queue.Resume();
        await queue.WhenIdleAsync();
        Assert.Equal(["x"], runner.Started);
    }

    [Fact]
    public async Task ABlockedQueue_NeverStartsAnItem_UntilNothingBlocksIt()
    {
        using var temporary = new TemporaryDirectory();
        var runner = new ControllableJobRunner();
        using var queue = CreateQueue(runner);
        var blocked = true;
        queue.IsBlocked = () => blocked;

        queue.Enqueue([Item(temporary.Path, "x")]);
        queue.Kick();
        await queue.WhenIdleAsync();
        Assert.Empty(runner.Started);
        Assert.Equal("Waiting to start · 1 queued", queue.StatusText);

        blocked = false;
        queue.Kick();
        await queue.WhenIdleAsync();
        Assert.Equal(["x"], runner.Started);
    }

    [Fact]
    public void Enqueue_IsRefused_WhenTheDefaultModelIsNotInstalled()
    {
        using var temporary = new TemporaryDirectory();
        var models = new StubModelManager();
        models.SetInstalled();
        var runner = new ControllableJobRunner();
        using var queue = CreateQueue(runner, models);

        var result = queue.Enqueue([Item(temporary.Path, "x")]);

        Assert.True(result.IsRefused);
        Assert.Contains("not installed", result.RefusalMessage, StringComparison.Ordinal);
        Assert.Contains("Small (English)", result.RefusalMessage, StringComparison.Ordinal);
        Assert.False(queue.IsActive);
        Assert.Empty(runner.Started);
    }

    [Fact]
    public async Task StopAsync_CancelsTheRunningItem_AndDropsTheQueue()
    {
        using var temporary = new TemporaryDirectory();
        var runner = new ControllableJobRunner { Gated = true };
        using var queue = CreateQueue(runner);
        queue.Enqueue([Item(temporary.Path, "a"), Item(temporary.Path, "b")]);
        await WaitForAsync(() => queue.RunningRecordingId == "a");

        await queue.StopAsync();

        Assert.False(queue.IsActive);
        Assert.Equal(["a"], runner.Started);
    }
}

public sealed class TranscriptionQueueViewModelTests
{
    private static readonly AudioDeviceInfo Mic = new("mic-1", "Mic");

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private static async Task SaveTranscriptAsync(MainWindowViewModelTests.Fixture fixture, RecordingCatalogItem recording, TranscriptStatus status)
    {
        await fixture.TranscriptRepository.SaveAsync(
            recording.DirectoryPath,
            new Transcript
            {
                RecordingId = recording.Metadata.Id,
                GeneratedAt = DateTimeOffset.Now,
                Model = TranscriptionModel.SmallEn,
                Language = "en",
                DurationMs = 3_000,
                Status = status,
                Segments =
                [
                    new TranscriptSegment
                    {
                        Id = "old",
                        Source = TranscriptSource.You,
                        Start = TimeSpan.Zero,
                        End = TimeSpan.FromSeconds(1),
                        OriginalText = "Old text",
                        Text = "Old text",
                    },
                ],
            });
    }

    [Fact]
    public async Task TranscribeAllUntranscribed_QueuesOnlyRecordingsWithNoOrPartialTranscript()
    {
        var runner = new ControllableJobRunner { Gated = true };
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(queueRunner: runner);
        var none = await fixture.CreateCompletedRecordingAsync("None");
        var done = await fixture.CreateCompletedRecordingAsync("Done");
        var partial = await fixture.CreateCompletedRecordingAsync("Partial");
        await SaveTranscriptAsync(fixture, done, TranscriptStatus.Complete);
        await SaveTranscriptAsync(fixture, partial, TranscriptStatus.Partial);
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.TranscribeAllUntranscribedCommand.Execute(null);
        await WaitForAsync(() => runner.Started.Count == 1);
        var queued = new HashSet<string>(runner.Started.Concat(fixture.Queue!.PendingIds), StringComparer.Ordinal);

        Assert.Equal(new HashSet<string>([none.Metadata.Id, partial.Metadata.Id], StringComparer.Ordinal), queued);
        Assert.DoesNotContain(done.Metadata.Id, queued);
        Assert.Equal("Transcribing 1 of 2", fixture.ViewModel.QueueSummaryText);
        Assert.True(fixture.ViewModel.IsQueueActive);

        var rows = fixture.ViewModel.Recordings.ToDictionary(row => row.Item.Metadata.Id);
        Assert.True(rows[runner.Started[0]].IsTranscribing);
        Assert.Equal("Transcribing", rows[runner.Started[0]].Chips.Last(chip => chip.Kind == RowChipKind.Accent).Text);
        var waiting = queued.Single(id => id != runner.Started[0]);
        Assert.Equal("Queued", rows[waiting].Chips.First(chip => chip.Kind == RowChipKind.Accent).Text);

        runner.ReleaseAll();
        await fixture.Queue.WhenIdleAsync();
        Assert.Equal("Queue finished · 2 done", fixture.ViewModel.QueueSummaryText);
        Assert.Contains(rows[none.Metadata.Id].Chips, chip => chip is { Text: "Done", Kind: RowChipKind.Success });
        Assert.Equal(TranscriptStatus.Complete, rows[none.Metadata.Id].TranscriptStatus);
    }

    [Fact]
    public async Task TranscribeSelected_QueuesTheTickedRows_EvenOnesThatAlreadyHaveATranscript()
    {
        var runner = new ControllableJobRunner();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(queueRunner: runner);
        var one = await fixture.CreateCompletedRecordingAsync("One");
        var two = await fixture.CreateCompletedRecordingAsync("Two");
        await fixture.CreateCompletedRecordingAsync("Three");
        await SaveTranscriptAsync(fixture, two, TranscriptStatus.Complete);
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.ToggleBatchSelectModeCommand.Execute(null);
        Assert.False(fixture.ViewModel.CanTranscribeSelected);
        foreach (var row in fixture.ViewModel.Recordings.Where(row => row.Item.Metadata.Id == one.Metadata.Id || row.Item.Metadata.Id == two.Metadata.Id))
        {
            row.IsBatchSelected = true;
        }

        Assert.Equal(2, fixture.ViewModel.BatchSelectedCount);
        Assert.Equal("Transcribe selected (2)", fixture.ViewModel.TranscribeSelectedLabel);
        fixture.ViewModel.TranscribeSelectedCommand.Execute(null);
        await fixture.Queue!.WhenIdleAsync();

        Assert.Equal(new HashSet<string>([one.Metadata.Id, two.Metadata.Id], StringComparer.Ordinal), runner.Started.ToHashSet(StringComparer.Ordinal));
        Assert.Equal(0, fixture.ViewModel.BatchSelectedCount);
    }

    [Fact]
    public async Task TheBatchActions_RefuseWithAClearMessage_WhenTheDefaultModelIsNotInstalled()
    {
        var runner = new ControllableJobRunner();
        var models = new StubModelManager();
        models.SetInstalled();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(modelManager: models, queueRunner: runner);
        await fixture.CreateCompletedRecordingAsync("One");
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.TranscribeAllUntranscribedCommand.Execute(null);

        Assert.Contains("not installed", fixture.ViewModel.QueueMessage, StringComparison.Ordinal);
        Assert.True(fixture.ViewModel.HasQueueMessage);
        Assert.False(fixture.ViewModel.IsQueueActive);
        Assert.Empty(runner.Started);
    }

    [Fact]
    public async Task RequestingARecording_WhileTheQueueRuns_PreemptsIt_AndTheQueueResumesAfterStop()
    {
        var runner = new ControllableJobRunner { Gated = true };
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(queueRunner: runner);
        await fixture.CreateCompletedRecordingAsync("A");
        await fixture.CreateCompletedRecordingAsync("B");
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.TranscribeAllUntranscribedCommand.Execute(null);
        await WaitForAsync(() => runner.Started.Count == 1);
        var first = runner.Started[0];

        // Queued work alone never blocks the Record button, the tray item or the hotkey.
        Assert.True(fixture.ViewModel.CanRecord);
        Assert.True(fixture.ViewModel.CanStartRecordingFromShortcut);

        await fixture.ViewModel.StartRecordingCommand.ExecuteAsync(null);

        Assert.Equal(RecordingState.Recording, fixture.ViewModel.CurrentState);
        Assert.True(fixture.Queue!.IsPaused);
        Assert.Null(fixture.Queue.RunningRecordingId);
        Assert.Equal(first, fixture.Queue.PendingIds[0]);
        Assert.Equal(2, fixture.Queue.PendingIds.Count);
        Assert.Equal([first], runner.Started);
        Assert.Contains("Paused while recording", fixture.ViewModel.QueueSummaryText, StringComparison.Ordinal);

        await fixture.ViewModel.StopRecordingCommand.ExecuteAsync(null);
        await WaitForAsync(() => runner.Started.Count == 2);

        Assert.Equal([first, first], runner.Started);
        Assert.False(fixture.Queue.IsPaused);
        runner.ReleaseAll();
        await fixture.Queue.WhenIdleAsync();
        Assert.Equal(3, runner.Started.Count);
        Assert.Equal(1, runner.MaxConcurrent);
    }

    [Fact]
    public async Task TheHotkey_AlsoPreemptsTheQueue()
    {
        var runner = new ControllableJobRunner { Gated = true };
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(queueRunner: runner);
        await fixture.CreateCompletedRecordingAsync("A");
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.TranscribeAllUntranscribedCommand.Execute(null);
        await WaitForAsync(() => runner.Started.Count == 1);

        fixture.Hotkeys.Press(WhisperDesk.App.Services.HotkeyAction.ToggleRecording);
        await WaitForAsync(() => fixture.ViewModel.CurrentState == RecordingState.Recording);

        Assert.True(fixture.Queue!.IsPaused);
        Assert.Null(fixture.Queue.RunningRecordingId);
        Assert.Single(fixture.Queue.PendingIds);
        runner.ReleaseAll();
    }

    [Fact]
    public async Task TheQueue_NeverStartsAnItem_WhileARecordingIsRunning()
    {
        var runner = new ControllableJobRunner();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(queueRunner: runner);
        var recording = await fixture.CreateCompletedRecordingAsync("A");
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.SelectedMicrophone = Mic;
        await fixture.ViewModel.StartRecordingCommand.ExecuteAsync(null);

        var result = fixture.Queue!.Enqueue([recording]);
        fixture.Queue.Kick();
        await fixture.Queue.WhenIdleAsync();

        Assert.Equal(1, result.Added);
        Assert.Empty(runner.Started);
        Assert.False(fixture.ViewModel.CanTranscribeSelected);
        Assert.False(fixture.ViewModel.CanTranscribeAllUntranscribed);

        await fixture.ViewModel.StopRecordingCommand.ExecuteAsync(null);
        await fixture.Queue.WhenIdleAsync();
        Assert.Equal([recording.Metadata.Id], runner.Started);
    }

    [Fact]
    public async Task AFailedRecordingStart_ResumesThePausedQueue()
    {
        var runner = new ControllableJobRunner { Gated = true };
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(queueRunner: runner);
        await fixture.CreateCompletedRecordingAsync("A");
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.RecordingService.StartFailure = new InvalidOperationException("no device");
        fixture.ViewModel.TranscribeAllUntranscribedCommand.Execute(null);
        await WaitForAsync(() => runner.Started.Count == 1);

        await fixture.ViewModel.StartRecordingCommand.ExecuteAsync(null);
        await WaitForAsync(() => runner.Started.Count == 2);

        Assert.False(fixture.Queue!.IsPaused);
        runner.ReleaseAll();
        await fixture.Queue.WhenIdleAsync();
    }

    [Fact]
    public async Task AManualTranscription_StillBlocksRecording_AndHoldsTheQueueBack()
    {
        var runner = new ControllableJobRunner();
        var engine = new GatedTranscriptionEngine();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(queueRunner: runner, transcriptionEngine: engine);
        var open = await fixture.CreateCompletedRecordingAsync("Open");
        var other = await fixture.CreateCompletedRecordingAsync("Other");
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.SelectedMicrophone = Mic;
        await fixture.SelectRecordingAsync(open);

        var manual = fixture.ViewModel.Transcription.TranscribeCommand.ExecuteAsync(null);
        await WaitForAsync(() => fixture.ViewModel.Transcription.IsTranscribing);

        Assert.False(fixture.ViewModel.CanRecord);
        Assert.False(fixture.ViewModel.CanStartRecordingFromShortcut);

        // The queue waits for the user's own run instead of starting a second Whisper run beside it.
        fixture.Queue!.Enqueue([other]);
        fixture.Queue.Kick();
        Assert.Empty(runner.Started);

        engine.Release();
        await manual;
        await fixture.Queue.WhenIdleAsync();

        Assert.Equal([other.Metadata.Id], runner.Started);
    }

    [Fact]
    public async Task OpeningARecordingTheQueueIsTranscribing_ShowsItInProgress_AndFinishingReloadsTheTranscript()
    {
        var runner = new ControllableJobRunner { Gated = true };
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(queueRunner: runner);
        var recording = await fixture.CreateCompletedRecordingAsync("Busy");
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.TranscribeAllUntranscribedCommand.Execute(null);
        await WaitForAsync(() => runner.Started.Count == 1);

        await fixture.SelectRecordingAsync(recording);
        var transcription = fixture.ViewModel.Transcription;

        Assert.True(transcription.IsOpenRecordingQueueRunning);
        Assert.False(transcription.CanTranscribe);
        Assert.False(transcription.IsBusy);
        Assert.Equal("Transcribing", transcription.StatusChipText);
        Assert.False(fixture.ViewModel.CanDeleteRecording);
        Assert.Null(transcription.Transcript);

        runner.ReleaseAll();
        await fixture.Queue!.WhenIdleAsync();

        Assert.NotNull(transcription.Transcript);
        Assert.Equal("Queued text", transcription.Segments.Single().Segment.Text);
        Assert.False(transcription.IsOpenRecordingInQueue);
        Assert.True(transcription.CanTranscribe);
        Assert.True(fixture.ViewModel.IsTranscriptTabSelected);
        Assert.True(fixture.ViewModel.CanDeleteRecording);
    }

    [Fact]
    public async Task CancelQueue_FromTheViewModel_LeavesTheLibraryWithNoQueuedMarks()
    {
        var runner = new ControllableJobRunner { Gated = true };
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(queueRunner: runner);
        await fixture.CreateCompletedRecordingAsync("A");
        await fixture.CreateCompletedRecordingAsync("B");
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.TranscribeAllUntranscribedCommand.Execute(null);
        await WaitForAsync(() => runner.Started.Count == 1);

        fixture.ViewModel.CancelQueueCommand.Execute(null);
        await fixture.Queue!.WhenIdleAsync();

        Assert.False(fixture.ViewModel.IsQueueActive);
        Assert.All(fixture.ViewModel.Recordings, row => Assert.Null(row.QueueState));
        Assert.All(fixture.ViewModel.Recordings, row => Assert.False(row.IsTranscribing));
        Assert.Equal("Queue cancelled · 0 done", fixture.ViewModel.QueueSummaryText);
    }

    [Fact]
    public async Task TheCompressionIdleGate_TreatsARunningQueueAsBusy()
    {
        var runner = new ControllableJobRunner { Gated = true };
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(queueRunner: runner);
        await fixture.CreateCompletedRecordingAsync("A");
        await fixture.ViewModel.InitializeAsync();
        ICompressionActivityGate gate = fixture.ViewModel;
        Assert.True(gate.IsIdle);

        fixture.ViewModel.TranscribeAllUntranscribedCommand.Execute(null);
        await WaitForAsync(() => runner.Started.Count == 1);
        Assert.False(gate.IsIdle);

        runner.ReleaseAll();
        await fixture.Queue!.WhenIdleAsync();
        Assert.True(gate.IsIdle);
    }

    [Fact]
    public async Task Shutdown_CancelsTheQueueCleanly()
    {
        var runner = new ControllableJobRunner { Gated = true };
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(queueRunner: runner);
        await fixture.CreateCompletedRecordingAsync("A");
        await fixture.CreateCompletedRecordingAsync("B");
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.TranscribeAllUntranscribedCommand.Execute(null);
        await WaitForAsync(() => runner.Started.Count == 1);

        await fixture.ViewModel.ShutdownAsync(default, maximized: false);

        Assert.False(fixture.Queue!.IsActive);
        Assert.Single(runner.Started);
    }
}
