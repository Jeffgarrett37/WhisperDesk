using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

public sealed class ModelOptionViewModel(ModelDescriptor descriptor)
{
    public TranscriptionModel Model => descriptor.Model;

    public string DisplayName => descriptor.DisplayName;

    public string Description => descriptor.Description;

    public bool IsInstalled => descriptor.IsInstalled;

    public string StateLabel => IsInstalled ? "Installed" : "Not installed";

    public string DisplayLabel => $"{DisplayName} — {Description}";
}
