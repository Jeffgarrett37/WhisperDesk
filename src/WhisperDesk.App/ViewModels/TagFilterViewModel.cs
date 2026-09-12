using CommunityToolkit.Mvvm.ComponentModel;

namespace WhisperDesk.App.ViewModels;

/// <summary>
/// One tag filter chip in the library sidebar: the tag's name, how many recordings carry it, and
/// whether it is currently selected. Mirrors <see cref="SpeakerViewModel"/>'s
/// event-on-change pattern so the parent view model can re-apply the library filter whenever any
/// chip's selection changes, without each chip needing to know about the library at all.
/// </summary>
public sealed partial class TagFilterViewModel : ObservableObject
{
    public TagFilterViewModel(string name, int count)
    {
        Name = name;
        Count = count;
    }

    public string Name { get; }

    public int Count { get; }

    public string Label => $"{Name} ({Count})";

    [ObservableProperty]
    private bool isSelected;

    public event EventHandler? SelectionChanged;

    partial void OnIsSelectedChanged(bool value)
    {
        _ = value;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }
}
