using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

public sealed class ModelOptionViewModel(ModelDescriptor descriptor, bool isRecommended = false)
{
    public TranscriptionModel Model => descriptor.Model;

    public string DisplayName => descriptor.DisplayName;

    public string Description => descriptor.Description;

    public bool IsInstalled => descriptor.IsInstalled;

    public bool IsRecommended => isRecommended;

    public bool CanDownload => !IsInstalled;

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
}
