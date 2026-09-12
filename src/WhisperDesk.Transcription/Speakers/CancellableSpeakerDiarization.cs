namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// Wraps a diarization call so a cancellation request returns control to the caller immediately,
/// even while a native chunk the diarizer already started is still in flight (the token is checked
/// only between chunks, so one chunk cannot be interrupted mid-flight). The abandoned task is never
/// left unobserved: it is awaited by a background continuation that reports its outcome through
/// <paramref name="onAbandoned"/> once it eventually finishes, satisfying the no-unobserved-task
/// rule in AGENTS.md without making the caller wait for it.
/// </summary>
public static class CancellableSpeakerDiarization
{
    /// <param name="diarize">Starts the diarization call, given the cancellation token to observe internally.</param>
    /// <param name="onAbandoned">
    /// Invoked exactly once, from a background continuation, after a cancelled call's abandoned task
    /// finally finishes. Receives the task's exception if it faulted, or null if it completed (or was
    /// itself cancelled) without one. Never invoked when the call was not cancelled.
    /// </param>
    public static async Task<IReadOnlyList<SpeakerSpan>> RunAsync(
        Func<CancellationToken, Task<IReadOnlyList<SpeakerSpan>>> diarize,
        Action<Exception?> onAbandoned,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(diarize);
        ArgumentNullException.ThrowIfNull(onAbandoned);

        var diarizeTask = diarize(cancellationToken);
        try
        {
            return await diarizeTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!diarizeTask.IsCompleted)
        {
            // WaitAsync returned because the token was cancelled, not because diarizeTask finished.
            // Observe its eventual completion in the background so it can never surface as an
            // unobserved task exception, without making this caller wait for it.
            _ = diarizeTask.ContinueWith(
                completed => onAbandoned(completed.IsFaulted ? completed.Exception : null),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }
    }
}
