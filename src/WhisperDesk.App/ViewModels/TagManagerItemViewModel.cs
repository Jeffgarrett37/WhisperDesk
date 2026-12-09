using CommunityToolkit.Mvvm.ComponentModel;

namespace WhisperDesk.App.ViewModels;

/// <summary>
/// One row of the Settings tag manager: a tag, how many recordings carry it, and the inline rename
/// editor state. The commands that act on it live on <see cref="MainWindowViewModel"/>.
/// </summary>
public sealed partial class TagManagerItemViewModel : ObservableObject
{
    public TagManagerItemViewModel(string name, int count)
    {
        Name = name;
        Count = count;
        editText = name;
    }

    public string Name { get; }

    public int Count { get; }

    public string CountLabel => Count == 1 ? "1 recording" : $"{Count} recordings";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotEditing))]
    private bool isEditing;

    public bool IsNotEditing => !IsEditing;

    [ObservableProperty]
    private string editText;
}
