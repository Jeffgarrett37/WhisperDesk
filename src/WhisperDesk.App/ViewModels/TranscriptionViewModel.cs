using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

public partial class TranscriptionViewModel(
    IModelManager modelManager,
    ITranscriptionEngine transcriptionEngine,
    ITranscriptRepository transcriptRepository,
    ILogger<TranscriptionViewModel> logger) : ObservableObject, IDisposable
{
    private CancellationTokenSource? activeOperation;
    private RecordingCatalogItem? recording;

    [ObservableProperty]
    private ModelOptionViewModel? selectedModel;

    [ObservableProperty]
    private string selectedLanguage = "auto";

    [ObservableProperty]
    private Transcript? transcript;

    [ObservableProperty]
    private bool isTranscribing;

    [ObservableProperty]
    private bool isDownloading;

    [ObservableProperty]
    private bool isProgressIndeterminate;

    [ObservableProperty]
    private double progressValue;

    [ObservableProperty]
    private string statusMessage = "Choose a model to transcribe after recording.";

    [ObservableProperty]
    private string? errorMessage;

    public ObservableCollection<ModelOptionViewModel> Models { get; } = [];

    public IReadOnlyList<LanguageOption> Languages { get; } =
    [
        new("auto", "Auto detect"),
        new("en", "English"),
    ];

    public bool IsBusy => IsTranscribing || IsDownloading;

    public bool HasTranscript => Transcript is not null;

    public bool CanDownload => recording is not null && SelectedModel is { IsInstalled: false } && !IsBusy;

    public bool CanDelete => SelectedModel is { IsInstalled: true } && !IsBusy;

    public bool CanTranscribe => recording is not null && SelectedModel is { IsInstalled: true } && !IsBusy;

    public bool CanCancel => IsBusy;

    public string TranscriptSummary => Transcript is null
        ? "No transcript yet"
        : $"{Transcript.Segments.Count} segments · {Transcript.Status}";

    public async Task LoadRecordingAsync(
        RecordingCatalogItem? value,
        TranscriptionModel preferredModel = TranscriptionModel.SmallEn,
        string preferredLanguage = "auto")
    {
        Cancel();
        recording = value;
        SelectedLanguage = Languages.Any(item => item.Code == preferredLanguage) ? preferredLanguage : "auto";
        RefreshModels(preferredModel);
        Transcript = value is null
            ? null
            : await transcriptRepository.TryLoadAsync(value.DirectoryPath).ConfigureAwait(true);
        ErrorMessage = null;
        StatusMessage = Transcript is null
            ? "Recording is ready for optional local transcription."
            : Transcript.Status == TranscriptStatus.Complete
                ? "Transcript loaded"
                : "Partial transcript loaded; retry is available.";
        NotifyDerivedProperties();
    }

    [RelayCommand]
    private async Task DownloadModelAsync()
    {
        if (!CanDownload || SelectedModel is null)
        {
            return;
        }

        var selected = SelectedModel.Model;
        activeOperation = new CancellationTokenSource();
        IsDownloading = true;
        IsProgressIndeterminate = true;
        ProgressValue = 0;
        ErrorMessage = null;
        StatusMessage = $"Downloading {SelectedModel.DisplayName}…";
        NotifyDerivedProperties();

        try
        {
            var progress = new Progress<ModelDownloadProgress>(value =>
            {
                IsProgressIndeterminate = value.Fraction is null;
                ProgressValue = value.Fraction ?? 0;
                StatusMessage = value.TotalBytes is > 0
                    ? $"Downloading {SelectedModel?.DisplayName} · {value.Fraction:P0}"
                    : $"Downloading {SelectedModel?.DisplayName} · {FormatBytes(value.BytesReceived)}";
            });
            await modelManager.DownloadAsync(selected, progress, activeOperation.Token);
            RefreshModels(selected);
            StatusMessage = $"{SelectedModel?.DisplayName} is installed.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Model download canceled.";
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Model download failed: {exception.Message}";
            StatusMessage = "Model download failed. You can retry.";
            logger.LogError(exception, "Model {Model} download failed", selected);
        }
        finally
        {
            activeOperation.Dispose();
            activeOperation = null;
            IsDownloading = false;
            IsProgressIndeterminate = false;
            NotifyDerivedProperties();
        }
    }

    [RelayCommand]
    private async Task DeleteModelAsync()
    {
        if (!CanDelete || SelectedModel is null)
        {
            return;
        }

        var selected = SelectedModel.Model;
        await modelManager.DeleteAsync(selected);
        RefreshModels(selected);
        StatusMessage = $"{SelectedModel?.DisplayName} was removed.";
        NotifyDerivedProperties();
    }

    [RelayCommand]
    private async Task TranscribeAsync()
    {
        if (!CanTranscribe || recording is null || SelectedModel is null)
        {
            return;
        }

        activeOperation = new CancellationTokenSource();
        IsTranscribing = true;
        IsProgressIndeterminate = true;
        ProgressValue = 0;
        ErrorMessage = null;
        StatusMessage = "Preparing transcription…";
        NotifyDerivedProperties();

        try
        {
            var metadata = recording.Metadata;
            var microphonePath = ResolveSourcePath(recording.DirectoryPath, metadata.Microphone.File);
            var computerPath = ResolveSourcePath(recording.DirectoryPath, metadata.ComputerAudio.File);
            var request = new TranscriptionRequest(
                metadata.Id,
                recording.DirectoryPath,
                microphonePath,
                computerPath,
                recording.Duration,
                SelectedModel.Model,
                SelectedLanguage,
                TranscriptSource.You);
            var progress = new Progress<TranscriptionProgress>(value =>
            {
                IsProgressIndeterminate = value.Fraction is null;
                ProgressValue = value.Fraction ?? 0;
                StatusMessage = $"Track {value.TrackNumber} of {value.TrackCount} · {value.Source} · {value.Message}";
            });

            var generated = await transcriptionEngine.TranscribeAsync(request, progress, activeOperation.Token);
            await transcriptRepository.SaveAsync(recording.DirectoryPath, generated, activeOperation.Token);
            Transcript = generated;
            StatusMessage = generated.Status == TranscriptStatus.Complete
                ? "Transcription complete"
                : "Transcription completed partially. See the reported source error.";
            ErrorMessage = generated.Errors.Count == 0 ? null : string.Join(Environment.NewLine, generated.Errors);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Transcription canceled. The existing transcript was preserved.";
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Transcription failed: {exception.Message}";
            StatusMessage = "Transcription failed. The recording and existing transcript are safe.";
            logger.LogError(exception, "Transcription failed for recording {RecordingId}", recording.Metadata.Id);
        }
        finally
        {
            activeOperation.Dispose();
            activeOperation = null;
            IsTranscribing = false;
            IsProgressIndeterminate = false;
            NotifyDerivedProperties();
        }
    }

    [RelayCommand]
    private void Cancel() => activeOperation?.Cancel();

    public void Dispose()
    {
        activeOperation?.Cancel();
        activeOperation?.Dispose();
        activeOperation = null;
        GC.SuppressFinalize(this);
    }

    partial void OnSelectedModelChanged(ModelOptionViewModel? value)
    {
        _ = value;
        NotifyDerivedProperties();
    }

    partial void OnTranscriptChanged(Transcript? value)
    {
        _ = value;
        OnPropertyChanged(nameof(HasTranscript));
        OnPropertyChanged(nameof(TranscriptSummary));
    }

    partial void OnIsTranscribingChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(IsBusy));
    }

    partial void OnIsDownloadingChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(IsBusy));
    }

    private void RefreshModels(TranscriptionModel preferred)
    {
        Models.Clear();
        foreach (var descriptor in modelManager.GetModels())
        {
            Models.Add(new ModelOptionViewModel(descriptor));
        }

        SelectedModel = Models.FirstOrDefault(item => item.Model == preferred) ?? Models.FirstOrDefault();
    }

    private void NotifyDerivedProperties()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(CanTranscribe));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(TranscriptSummary));
    }

    private static string? ResolveSourcePath(string directory, string? fileName) =>
        string.IsNullOrWhiteSpace(fileName) ? null : Path.Combine(directory, fileName);

    private static string FormatBytes(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / (1024d * 1024 * 1024):0.0} GB",
        >= 1024L * 1024 => $"{bytes / (1024d * 1024):0.0} MB",
        _ => $"{bytes / 1024d:0.0} KB",
    };
}

public sealed record LanguageOption(string Code, string DisplayName);
