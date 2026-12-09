using WhisperDesk.Transcription.Speakers;

namespace WhisperDesk.Tests;

public sealed class CancellableSpeakerDiarizationTests
{
    [Fact]
    public async Task RunAsync_NotCancelled_ReturnsResultAndNeverInvokesAbandonedCallback()
    {
        IReadOnlyList<SpeakerSpan> expected = [new SpeakerSpan(TimeSpan.Zero, TimeSpan.FromSeconds(1), Cluster: 0)];
        var abandonedInvoked = false;

        var result = await CancellableSpeakerDiarization.RunAsync(
            _ => Task.FromResult(expected),
            _ => abandonedInvoked = true,
            CancellationToken.None);

        Assert.Same(expected, result);
        Assert.False(abandonedInvoked);
    }

    [Fact]
    public async Task RunAsync_TokenCancelledWhileDiarizeIsStillRunning_ReturnsImmediatelyAndLaterObservesAbandonedTask()
    {
        using var cts = new CancellationTokenSource();
        var gate = new TaskCompletionSource<IReadOnlyList<SpeakerSpan>>();
        Exception? abandonedException = null;
        var abandonedCallbackReached = new TaskCompletionSource();

        var runTask = CancellableSpeakerDiarization.RunAsync(
            _ => gate.Task, // ignores the token entirely, like an in-flight native chunk
            exception =>
            {
                abandonedException = exception;
                abandonedCallbackReached.TrySetResult();
            },
            cts.Token);

        cts.Cancel();

        await Assert.ThrowsAsync<TaskCanceledException>(() => runTask);
        Assert.False(gate.Task.IsCompleted, "the diarize call should still be running after the wrapper already returned");

        // Now let the abandoned call finish, and confirm it is still observed (never crashes as an
        // unobserved task exception) and the callback sees its outcome.
        gate.SetException(new InvalidOperationException("simulated native failure"));
        await abandonedCallbackReached.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.NotNull(abandonedException);
        Assert.IsType<InvalidOperationException>(abandonedException!.InnerException ?? abandonedException);
    }

    [Fact]
    public async Task RunAsync_DiarizeThrowsOperationCanceledOnItsOwn_PropagatesWithoutInvokingAbandonedCallback()
    {
        var abandonedInvoked = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CancellableSpeakerDiarization.RunAsync(
            token => Task.FromException<IReadOnlyList<SpeakerSpan>>(new OperationCanceledException(token)),
            _ => abandonedInvoked = true,
            CancellationToken.None));

        Assert.False(abandonedInvoked);
    }

    [Fact]
    public async Task WhenAbandonedWorkSettledAsync_WaitsForAnAbandonedChunkToReallyFinish()
    {
        using var cts = new CancellationTokenSource();
        var gate = new TaskCompletionSource<IReadOnlyList<SpeakerSpan>>();

        var runTask = CancellableSpeakerDiarization.RunAsync(_ => gate.Task, _ => { }, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAsync<TaskCanceledException>(() => runTask);

        var settled = CancellableSpeakerDiarization.WhenAbandonedWorkSettledAsync();
        Assert.False(settled.IsCompleted, "capture must not be allowed to start while the native chunk still runs");

        gate.SetResult([]);
        await settled.WaitAsync(TimeSpan.FromSeconds(2));
    }
}
