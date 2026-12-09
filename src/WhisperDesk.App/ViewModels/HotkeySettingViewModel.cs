using CommunityToolkit.Mvvm.ComponentModel;
using WhisperDesk.App.Services;

namespace WhisperDesk.App.ViewModels;

/// <summary>One row of Settings → Shortcuts: a global hotkey that can be changed, turned off, and shows whether Windows accepted it.</summary>
public sealed partial class HotkeySettingViewModel : ObservableObject
{
    private readonly Action<HotkeySettingViewModel> changed;
    private bool loading;

    public HotkeySettingViewModel(HotkeyAction action, string title, string description, HotkeyGesture defaultGesture, Action<HotkeySettingViewModel> changed)
    {
        Action = action;
        Title = title;
        Description = description;
        DefaultGesture = defaultGesture;
        gesture = defaultGesture;
        this.changed = changed;
    }

    public HotkeyAction Action { get; }

    public string Title { get; }

    public string Description { get; }

    public HotkeyGesture DefaultGesture { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GestureText))]
    private HotkeyGesture gesture;

    [ObservableProperty]
    private bool isEnabled = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(IsUnavailable))]
    private HotkeyStatus status = HotkeyStatus.Pending;

    public string GestureText => Gesture.Format();

    public bool IsUnavailable => Status == HotkeyStatus.Unavailable;

    public string StatusText => Status switch
    {
        HotkeyStatus.Active => "Active",
        HotkeyStatus.Unavailable => "Unavailable: another application is using this key combination",
        HotkeyStatus.Pending => "Starting",
        _ => "Off",
    };

    /// <summary>Applies a saved value without raising <c>changed</c> (the owner registers it afterwards).</summary>
    public void Load(HotkeyGesture savedGesture, bool enabled)
    {
        loading = true;
        try
        {
            Gesture = savedGesture;
            IsEnabled = enabled;
        }
        finally
        {
            loading = false;
        }
    }

    partial void OnIsEnabledChanged(bool value)
    {
        if (!loading)
        {
            changed(this);
        }
    }

    partial void OnGestureChanged(HotkeyGesture value)
    {
        if (!loading)
        {
            changed(this);
        }
    }
}
