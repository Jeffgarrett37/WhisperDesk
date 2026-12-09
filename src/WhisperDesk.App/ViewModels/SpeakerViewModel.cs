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

    /// <summary>The microphone speaker ("You"): always a single known person, so it is labelled "mic" and cannot be split.</summary>
    public bool IsMicrophone => Speaker.Source == TranscriptSource.You;

    public bool CanSplit => !IsMicrophone;

    /// <summary>"Remember this voice" is offered for every speaker except the microphone's "You".</summary>
    public bool CanRemember => !IsMicrophone;

    /// <summary>
    /// This speaker's position in <see cref="TranscriptionViewModel.Speakers"/> at the time it was
    /// added, used to pick a stable, consistent colour for its label (see
    /// <c>SpeakerColorConverter</c>). The mic speaker <c>you</c> is always added first in a mic+computer
    /// transcript, so it consistently gets index 0.
    /// </summary>
    public int ColorIndex { get; set; }

    [ObservableProperty]
    private string name;

    public event EventHandler? NameChanged;

    partial void OnNameChanged(string value)
    {
        Speaker.Name = value;
        NameChanged?.Invoke(this, EventArgs.Empty);
    }
}
