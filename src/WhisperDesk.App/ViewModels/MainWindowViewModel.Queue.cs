using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WhisperDesk.App.Services;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

/// <summary>
/// The library's batch transcription: multi-select, "Transcribe selected", "Transcribe all
/// untranscribed", the queue summary, and the hand-offs that keep recording and the transcript view
/// consistent with <see cref="TranscriptionQueueService"/>.
/// </summary>
public partial class MainWindowViewModel
{
    private TranscriptionQueueService? transcriptionQueue;

    /// <summary>The ids of rows ticked in Select mode. Survives a library reload, which rebuilds every row.</summary>
    private readonly HashSet<string> batchSelectedIds = new(StringComparer.Ordinal);

    /// <summary>The library is in Select mode: every row shows a tick box and the batch actions are offered.</summary>
    [ObservableProperty]
    private bool isBatchSelectMode;

    /// <summary>The last batch action's outcome in plain words ("Queued 3 recordings", or why nothing was queued); empty when none.</summary>
    [ObservableProperty]
    private string queueMessage = string.Empty;

    public bool HasQueueMessage => QueueMessage.Length > 0;

    public bool HasBatchQueue => transcriptionQueue is not null;

    /// <summary>"Select" or "Done": the Select-mode toggle's label.</summary>
    public string SelectModeLabel => IsBatchSelectMode ? "Done" : "Select";

    /// <summary>Visible rows that are ticked.</summary>
    public int BatchSelectedCount => Recordings.Count(row => row.IsBatchSelected);

    public string TranscribeSelectedLabel => BatchSelectedCount == 0
        ? "Transcribe selected"
        : string.Create(CultureInfo.InvariantCulture, $"Transcribe selected ({BatchSelectedCount})");

    public bool CanTranscribeSelected => transcriptionQueue is not null && !IsCaptureActive && BatchSelectedCount > 0;

    public bool CanTranscribeAllUntranscribed => transcriptionQueue is not null && !IsCaptureActive;

    /// <summary>"Transcribing 2 of 7", "Paused while recording · 5 waiting", or the last batch's outcome; empty when there is none.</summary>
    public string QueueSummaryText => transcriptionQueue?.StatusText ?? string.Empty;

    public bool IsQueueSummaryVisible => QueueSummaryText.Length > 0;

    /// <summary>There is queued or running work, so Cancel queue is offered.</summary>
    public bool IsQueueActive => transcriptionQueue?.IsActive ?? false;

    /// <summary>A finished batch's summary is showing and can be dismissed.</summary>
    public bool CanClearQueueSummary => IsQueueSummaryVisible && !IsQueueActive;

    /// <summary>Hooks the queue up. Called once from the constructor; the queue itself is optional so headless tests can omit it.</summary>
    private void AttachTranscriptionQueue(TranscriptionQueueService? queue)
    {
        transcriptionQueue = queue;
        if (queue is null)
        {
            return;
        }

        queue.OptionsProvider = BuildQueueJobOptions;
        queue.IsBlocked = IsQueueBlocked;
        queue.Changed += OnTranscriptionQueueChanged;
        queue.ItemFinished += OnTranscriptionQueueItemFinished;
    }

    private void DetachTranscriptionQueue()
    {
        if (transcriptionQueue is null)
        {
            return;
        }

        transcriptionQueue.Changed -= OnTranscriptionQueueChanged;
        transcriptionQueue.ItemFinished -= OnTranscriptionQueueItemFinished;
    }

    /// <summary>The Settings defaults a queued item runs with: the default model and language, and the engine and speaker options.</summary>
    private TranscriptionJobOptions BuildQueueJobOptions() => new(
        Transcription.DefaultModel ?? GetPreferredTranscriptionModel(),
        Transcription.SelectedLanguage,
        Transcription.GpuDeviceIndex,
        Transcription.ThreadCount,
        Transcription.UseFlashAttention,
        Transcription.IdentifySpeakers,
        Transcription.ExpectedSpeakerCount,
        Transcription.SpeakerMatchThreshold);

    /// <summary>
    /// A queued item must not start while a capture is on its way, running or finishing, or while the
    /// user's own transcription or speaker identification is running (only one Whisper run at a time).
    /// </summary>
    private bool IsQueueBlocked() =>
        IsCaptureActive ||
        recordingService.Progress.State is RecordingState.Preparing or RecordingState.Recording or RecordingState.Stopping ||
        Transcription.IsTranscribing ||
        Transcription.IsReidentifying;

    [RelayCommand]
    private void ToggleBatchSelectMode()
    {
        IsBatchSelectMode = !IsBatchSelectMode;
        if (!IsBatchSelectMode)
        {
            ClearBatchSelection();
        }
    }

    partial void OnIsBatchSelectModeChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(SelectModeLabel));
        RefreshBatchProperties();
    }

    partial void OnQueueMessageChanged(string value)
    {
        _ = value;
        OnPropertyChanged(nameof(HasQueueMessage));
    }

    private void ClearBatchSelection()
    {
        batchSelectedIds.Clear();
        foreach (var row in recordingItemsById.Values)
        {
            row.IsBatchSelected = false;
        }

        RefreshBatchProperties();
    }

    /// <summary>Queues the ticked rows (completed recordings only), including ones that already have a transcript.</summary>
    [RelayCommand]
    private void TranscribeSelected()
    {
        if (transcriptionQueue is null || IsCaptureActive)
        {
            return;
        }

        var rows = Recordings.Where(row => row.IsBatchSelected).ToList();
        if (rows.Count == 0)
        {
            QueueMessage = "Tick the recordings to transcribe first.";
            return;
        }

        EnqueueRows(rows);
        foreach (var row in rows)
        {
            row.IsBatchSelected = false;
        }

        batchSelectedIds.Clear();
        RefreshBatchProperties();
    }

    /// <summary>Queues every recording that has no transcript or only a partial one. Completed transcripts are left alone.</summary>
    [RelayCommand]
    private void TranscribeAllUntranscribed()
    {
        if (transcriptionQueue is null || IsCaptureActive)
        {
            return;
        }

        var rows = allRecordings
            .Select(recording => recordingItemsById.GetValueOrDefault(recording.Metadata.Id))
            .OfType<RecordingListItemViewModel>()
            .Where(row => row.TranscriptStatus != TranscriptStatus.Complete)
            .ToList();
        if (rows.Count == 0)
        {
            QueueMessage = "Nothing to transcribe: every recording already has a transcript.";
            return;
        }

        EnqueueRows(rows);
    }

    private void EnqueueRows(List<RecordingListItemViewModel> rows)
    {
        // The recording the user is transcribing by hand right now is left to that run.
        var manualId = Transcription.IsTranscribing ? transcribingRecordingId : null;
        var candidates = rows
            .Where(row => !string.Equals(row.Item.Metadata.Id, manualId, StringComparison.Ordinal))
            .Select(row => row.Item)
            .ToList();
        var outcome = transcriptionQueue!.Enqueue(candidates);
        if (outcome.IsRefused)
        {
            QueueMessage = outcome.RefusalMessage!;
        }
        else
        {
            var skipped = outcome.Skipped + (rows.Count - candidates.Count);
            QueueMessage = outcome.Added == 0
                ? "Nothing was queued: those recordings are already queued or cannot be transcribed."
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"Queued {outcome.Added} {(outcome.Added == 1 ? "recording" : "recordings")}{(skipped > 0 ? $", skipped {skipped}" : string.Empty)}.");
        }

        RefreshQueueState();
    }

    [RelayCommand]
    private void CancelQueue()
    {
        transcriptionQueue?.CancelAll();
        QueueMessage = string.Empty;
    }

    [RelayCommand]
    private void ClearQueueSummary()
    {
        transcriptionQueue?.ClearFinished();
        QueueMessage = string.Empty;
        RefreshQueueState();
    }

    private void OnBatchRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(RecordingListItemViewModel.IsBatchSelected) || sender is not RecordingListItemViewModel row)
        {
            return;
        }

        if (row.IsBatchSelected)
        {
            batchSelectedIds.Add(row.Item.Metadata.Id);
        }
        else
        {
            batchSelectedIds.Remove(row.Item.Metadata.Id);
        }

        RefreshBatchProperties();
    }

    private void RefreshBatchProperties()
    {
        OnPropertyChanged(nameof(BatchSelectedCount));
        OnPropertyChanged(nameof(TranscribeSelectedLabel));
        OnPropertyChanged(nameof(CanTranscribeSelected));
        OnPropertyChanged(nameof(CanTranscribeAllUntranscribed));
    }

    /// <summary>Gives a freshly built library row its batch tick and queue mark (the library reloads into new rows).</summary>
    private void InitializeBatchRow(RecordingListItemViewModel row)
    {
        row.IsBatchSelected = batchSelectedIds.Contains(row.Item.Metadata.Id);
        row.PropertyChanged += OnBatchRowPropertyChanged;
    }

    private void OnTranscriptionQueueChanged(object? sender, EventArgs e)
    {
        _ = sender;
        _ = e;
        RefreshQueueState();
    }

    /// <summary>
    /// Re-applies the queue to everything that shows it: the row chips, the open recording's transcript
    /// card, the summary line and the recording-related commands.
    /// </summary>
    private void RefreshQueueState()
    {
        ApplyTranscribingRows();
        RefreshQueueContext();
        OnPropertyChanged(nameof(QueueSummaryText));
        OnPropertyChanged(nameof(IsQueueSummaryVisible));
        OnPropertyChanged(nameof(IsQueueActive));
        OnPropertyChanged(nameof(CanClearQueueSummary));
        RefreshBatchProperties();
    }

    /// <summary>
    /// Tells the transcript view whether the queue is working and where the open recording stands in
    /// it, so it shows the recording as in progress (and offers no second run) instead of idle.
    /// </summary>
    private void RefreshQueueContext()
    {
        if (transcriptionQueue is null)
        {
            return;
        }

        QueueItemSnapshot? open = null;
        if (CurrentRecording is { } current)
        {
            transcriptionQueue.Snapshot().TryGetValue(current.Metadata.Id, out open);
        }

        Transcription.SetQueueContext(transcriptionQueue.IsTranscribing, open?.State, open?.Fraction);
        OnPropertyChanged(nameof(CanDeleteRecording));
    }

    /// <summary>
    /// Mirrors the user's own running transcription and the queue's running item onto the library rows
    /// ("Transcribing 62%"), and the queue's Queued, Done and Failed marks.
    /// </summary>
    private void ApplyTranscribingRows()
    {
        var manualId = Transcription.IsTranscribing ? transcribingRecordingId : null;
        var snapshot = transcriptionQueue?.Snapshot();
        foreach (var (id, item) in recordingItemsById)
        {
            var manual = manualId is not null && string.Equals(id, manualId, StringComparison.Ordinal);
            QueueItemSnapshot? queued = null;
            snapshot?.TryGetValue(id, out queued);
            var queueRunning = queued?.State == QueueItemState.Transcribing;
            item.IsTranscribing = manual || queueRunning;
            item.TranscribingFraction = manual
                ? (Transcription.IsProgressIndeterminate ? null : Transcription.ProgressValue)
                : queueRunning ? queued!.Fraction : null;
            item.QueueState = queued?.State;
        }
    }

    private void OnTranscriptionQueueItemFinished(object? sender, QueueItemFinishedEventArgs e)
    {
        _ = sender;
        var id = e.Recording.Metadata.Id;
        if (e.Transcript is not { } transcript)
        {
            return;
        }

        if (recordingItemsById.TryGetValue(id, out var row))
        {
            row.TranscriptStatus = transcript.Status;
        }

        if (string.Equals(CurrentRecording?.Metadata.Id, id, StringComparison.Ordinal))
        {
            // The open recording: show the new transcript. The Transcript change re-indexes it.
            Transcription.AdoptQueuedTranscript(id, transcript);
        }
        else
        {
            // Searchable without a restart, like a transcript made from the open recording. The current
            // library entry is used so a rename made while it was queued is indexed under its new name.
            var recording = allRecordings.FirstOrDefault(item => string.Equals(item.Metadata.Id, id, StringComparison.Ordinal)) ?? e.Recording;
            LibrarySearchCompletion = ReindexCurrentRecordingAsync(recording);
        }
    }

    /// <summary>
    /// Recording was requested (button, tray or hotkey): pause the queue and stop the item it is
    /// running, which goes back to the front, so no Whisper run is left when capture starts.
    /// </summary>
    private async Task PauseQueueForRecordingAsync()
    {
        if (transcriptionQueue is null)
        {
            return;
        }

        try
        {
            await transcriptionQueue.PauseForRecordingAsync();
        }
        catch (Exception exception)
        {
            // The queue observes its own run failures; this is only a safety net so recording still starts.
            logger.LogError(exception, "Pausing the transcription queue for a recording failed");
        }
    }

    /// <summary>The recording has been finalized (or never started): let the queue carry on.</summary>
    private void ResumeQueueAfterRecording()
    {
        if (!IsCaptureActive)
        {
            transcriptionQueue?.Resume();
        }
    }
}
