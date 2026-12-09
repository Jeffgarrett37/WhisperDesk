using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WhisperDesk.App.Services;
using WhisperDesk.Transcription.Speakers;

namespace WhisperDesk.App.ViewModels;

/// <summary>One row of Settings, Voices: a remembered voice and the inline rename editor state.</summary>
public sealed partial class VoiceItemViewModel : ObservableObject
{
    public VoiceItemViewModel(Voiceprint voice)
    {
        Id = voice.Id;
        Name = voice.Name;
        SampleSeconds = voice.SampleSeconds;
        editText = voice.Name;
    }

    public string Id { get; }

    public string Name { get; }

    public double SampleSeconds { get; }

    /// <summary>How much speech the fingerprint was built from, in plain words.</summary>
    public string SampleLabel => SampleSeconds < 60
        ? string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, (int)Math.Round(SampleSeconds))} sec of speech")
        : string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Round(SampleSeconds / 60d)} min of speech");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotEditing))]
    private bool isEditing;

    public bool IsNotEditing => !IsEditing;

    [ObservableProperty]
    private string editText;
}

/// <summary>
/// The Settings, Voices section: the saved voice fingerprints with rename and delete. The store holds
/// numbers only (no audio), so deleting a voice is the whole of "forgetting" it.
/// </summary>
public sealed partial class VoicesSettingsViewModel(
    IVoiceprintStore? store,
    IDesktopDialogService dialogService,
    ILogger logger) : ObservableObject
{
    public ObservableCollection<VoiceItemViewModel> Items { get; } = [];

    public bool HasNoVoices => Items.Count == 0;

    /// <summary>The one-line explanation shown above the list.</summary>
    public string Explanation =>
        "Stored only on this PC, as a numeric voice fingerprint. No audio is kept. Remembered voices name matching speakers automatically.";

    [ObservableProperty]
    private string? message;

    /// <summary>Reloads the list from the store.</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (store is null)
        {
            return;
        }

        try
        {
            var voices = await store.ListAsync();
            Items.Clear();
            foreach (var voice in voices)
            {
                Items.Add(new VoiceItemViewModel(voice));
            }

            OnPropertyChanged(nameof(HasNoVoices));
        }
        catch (Exception exception)
        {
            Message = "The remembered voices could not be read.";
            logger.LogWarning(exception, "Remembered voices could not be listed");
        }
    }

    [RelayCommand]
    private void BeginRename(VoiceItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        foreach (var other in Items)
        {
            other.IsEditing = false;
        }

        item.EditText = item.Name;
        item.IsEditing = true;
    }

    [RelayCommand]
    private void CancelRename(VoiceItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        item.IsEditing = false;
        item.EditText = item.Name;
    }

    [RelayCommand]
    private async Task CommitRenameAsync(VoiceItemViewModel? item)
    {
        if (store is null || item is null || !item.IsEditing)
        {
            return;
        }

        var newName = item.EditText?.Trim() ?? string.Empty;
        if (newName.Length == 0)
        {
            Message = "A voice name cannot be empty.";
            return;
        }

        if (string.Equals(newName, item.Name, StringComparison.Ordinal))
        {
            CancelRename(item);
            return;
        }

        try
        {
            if (await store.RenameAsync(item.Id, newName))
            {
                Message = $"Renamed '{item.Name}' to '{newName}'.";
                await RefreshAsync();
            }
            else
            {
                Message = $"Another remembered voice is already called '{newName}'.";
            }
        }
        catch (Exception exception)
        {
            Message = "The voice could not be renamed.";
            logger.LogWarning(exception, "A remembered voice could not be renamed");
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(VoiceItemViewModel? item)
    {
        if (store is null || item is null)
        {
            return;
        }

        if (!dialogService.ConfirmVoiceDelete(item.Name))
        {
            return;
        }

        try
        {
            var name = item.Name;
            if (await store.DeleteAsync(item.Id))
            {
                Message = $"Forgot '{name}'.";
            }

            await RefreshAsync();
        }
        catch (Exception exception)
        {
            Message = "The voice could not be deleted.";
            logger.LogWarning(exception, "A remembered voice could not be deleted");
        }
    }
}
