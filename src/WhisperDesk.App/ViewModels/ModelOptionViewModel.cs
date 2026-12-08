using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

/// <summary>
/// One Whisper model row (Settings → Models, and the model pickers). The descriptor facts are fixed for the
/// row's life; the download state (<see cref="IsDownloading"/>, <see cref="DownloadProgress"/>) and the
/// "Default" mark are pushed in by <see cref="TranscriptionViewModel"/> while a download runs.
/// </summary>
public sealed partial class ModelOptionViewModel(
    ModelDescriptor descriptor,
    bool isRecommended = false,
    Action? cancelDownload = null) : ObservableObject
{
    /// <summary>This row's model is being downloaded right now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    [NotifyCanExecuteChangedFor(nameof(CancelDownloadCommand))]
    private bool isDownloading;

    /// <summary>Download progress, 0..1 (0 until the download reports a total size).</summary>
    [ObservableProperty]
    private double downloadProgress;

    /// <summary>The model the app uses unless a recording says otherwise (the selected model).</summary>
    [ObservableProperty]
    private bool isDefault;

    public TranscriptionModel Model => descriptor.Model;

    public string DisplayName => descriptor.DisplayName;

    public string Description => descriptor.Description;

    public bool IsInstalled => descriptor.IsInstalled;

    public bool IsRecommended => isRecommended;

    public bool CanDownload => !IsInstalled && !IsDownloading;

    public bool CanRemove => IsInstalled;

    public string StateLabel => IsInstalled ? "Installed" : "Not installed";

    public string SizeLabel => TranscriptionViewModel.FormatBytes(descriptor.ApproximateSizeBytes);

    public string BadgeLabel => Model switch
    {
        TranscriptionModel.LargeV3Turbo => "Best all-around",
        TranscriptionModel.LargeV3 => "Most accurate",
        TranscriptionModel.TinyEn => "Quickest",
        TranscriptionModel.BaseEn => "Fast usable pick",
        _ => string.Empty,
    };

    public string RecommendationLabel => IsRecommended ? "Recommended for this PC" : string.Empty;

    public string DisplayLabel => $"{DisplayName} — {Description} · {SizeLabel}";

    /// <summary>Stops the running download (the same cancellation the transcription card's Cancel uses).</summary>
    [RelayCommand(CanExecute = nameof(IsDownloading))]
    private void CancelDownload() => cancelDownload?.Invoke();

    /// <summary>Called by the owning view model to mirror the download it is running for this model.</summary>
    internal void SetDownloadState(bool downloading, double fraction)
    {
        DownloadProgress = Math.Clamp(fraction, 0.0, 1.0);
        IsDownloading = downloading;
    }
}
