using CommunityToolkit.Mvvm.ComponentModel;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

/// <summary>
/// Wraps a <see cref="TranscriptSpeaker"/> so its name is editable in the UI. Renaming writes
/// straight through to the underlying model (picked up automatically the next time the transcript
/// is saved) and raises <see cref="NameChanged"/> so the parent view model can refresh, in place,
/// the segment and turn labels that display this speaker's name.
/// </summary>
public sealed partial class SpeakerViewModel : ObservableObject
{
    public SpeakerViewModel(TranscriptSpeaker speaker)
    {
        Speaker = speaker;
        name = speaker.Name;
    }

    public TranscriptSpeaker Speaker { get; }

    public string Id => Speaker.Id;

    [ObservableProperty]
    private string name;

    public event EventHandler? NameChanged;

    partial void OnNameChanged(string value)
    {
        Speaker.Name = value;
        NameChanged?.Invoke(this, EventArgs.Empty);
    }
}
