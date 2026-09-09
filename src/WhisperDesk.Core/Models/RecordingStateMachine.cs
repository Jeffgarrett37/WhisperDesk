namespace WhisperDesk.Core.Models;

public sealed class RecordingStateMachine
{
    private static readonly Dictionary<RecordingState, HashSet<RecordingState>> AllowedTransitions =
        new Dictionary<RecordingState, HashSet<RecordingState>>
        {
            [RecordingState.Idle] = [RecordingState.Preparing],
            [RecordingState.Preparing] = [RecordingState.Recording, RecordingState.Stopping, RecordingState.Error],
            [RecordingState.Recording] = [RecordingState.Stopping, RecordingState.Error],
            [RecordingState.Stopping] = [RecordingState.Completed, RecordingState.Error],
            [RecordingState.Completed] = [RecordingState.Idle, RecordingState.Preparing],
            [RecordingState.Error] = [RecordingState.Idle, RecordingState.Preparing],
        };

    private readonly object gate = new();
    private RecordingState state = RecordingState.Idle;

    public event EventHandler<RecordingState>? StateChanged;

    public RecordingState State
    {
        get
        {
            lock (gate)
            {
                return state;
            }
        }
    }

    public bool CanTransitionTo(RecordingState next)
    {
        lock (gate)
        {
            return AllowedTransitions[state].Contains(next);
        }
    }

    public void TransitionTo(RecordingState next)
    {
        lock (gate)
        {
            if (!AllowedTransitions[state].Contains(next))
            {
                throw new InvalidOperationException($"Invalid recording-state transition: {state} -> {next}.");
            }

            state = next;
        }

        StateChanged?.Invoke(this, next);
    }
}
