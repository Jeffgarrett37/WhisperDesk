using WhisperDesk.Core.Models;

namespace WhisperDesk.Tests;

public sealed class RecordingStateMachineTests
{
    [Fact]
    public void FullSuccessfulLifecycle_IsAccepted()
    {
        var machine = new RecordingStateMachine();

        machine.TransitionTo(RecordingState.Preparing);
        machine.TransitionTo(RecordingState.Recording);
        machine.TransitionTo(RecordingState.Stopping);
        machine.TransitionTo(RecordingState.Completed);
        machine.TransitionTo(RecordingState.Idle);

        Assert.Equal(RecordingState.Idle, machine.State);
    }

    [Theory]
    [InlineData(RecordingState.Idle, RecordingState.Recording)]
    [InlineData(RecordingState.Preparing, RecordingState.Completed)]
    [InlineData(RecordingState.Recording, RecordingState.Preparing)]
    [InlineData(RecordingState.Stopping, RecordingState.Recording)]
    [InlineData(RecordingState.Completed, RecordingState.Stopping)]
    public void InvalidTransition_IsRejected(RecordingState initial, RecordingState invalidNext)
    {
        var machine = CreateInState(initial);

        var exception = Assert.Throws<InvalidOperationException>(() => machine.TransitionTo(invalidNext));

        Assert.Contains($"{initial} -> {invalidNext}", exception.Message, StringComparison.Ordinal);
        Assert.Equal(initial, machine.State);
    }

    [Fact]
    public void SecondStartWhileRecording_IsRejected()
    {
        var machine = CreateInState(RecordingState.Recording);

        Assert.False(machine.CanTransitionTo(RecordingState.Preparing));
        Assert.Throws<InvalidOperationException>(() => machine.TransitionTo(RecordingState.Preparing));
    }

    private static RecordingStateMachine CreateInState(RecordingState target)
    {
        var machine = new RecordingStateMachine();
        if (target == RecordingState.Idle)
        {
            return machine;
        }

        machine.TransitionTo(RecordingState.Preparing);
        if (target == RecordingState.Preparing)
        {
            return machine;
        }

        if (target == RecordingState.Error)
        {
            machine.TransitionTo(RecordingState.Error);
            return machine;
        }

        machine.TransitionTo(RecordingState.Recording);
        if (target == RecordingState.Recording)
        {
            return machine;
        }

        machine.TransitionTo(RecordingState.Stopping);
        if (target == RecordingState.Stopping)
        {
            return machine;
        }

        machine.TransitionTo(RecordingState.Completed);
        return machine;
    }
}
