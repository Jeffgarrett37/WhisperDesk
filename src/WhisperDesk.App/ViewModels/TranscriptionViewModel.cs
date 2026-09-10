using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WhisperDesk.App.Services;
using WhisperDesk.Audio.Playback;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

public partial class TranscriptionViewModel(
    IModelManager modelManager,
    ITranscriptionEngine transcriptionEngine,
    ITranscriptRepository transcriptRepository,
    ITranscriptExporter transcriptExporter,
    IPlaybackService playbackService,
    IDesktopDialogService dialogService,
    IClipboardService clipboardService,
    IAccelerationManager accelerationManager,
    ILogger<TranscriptionViewModel> logger) : ObservableObject, IDisposable
{
    private CancellationTokenSource? transcriptionOperation;
    private CancellationTokenSource? downloadOperation;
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

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private string searchStatus = string.Empty;

    [ObservableProperty]
    private TranscriptSegmentViewModel? selectedTranscriptSegment;

    [ObservableProperty]
    private TranscriptExportFormat selectedExportFormat = TranscriptExportFormat.Text;

    [ObservableProperty]
    private int gpuDeviceIndex;

    [ObservableProperty]
    private int threadCount;

    [ObservableProperty]
    private bool useFlashAttention;

    public ObservableCollection<ModelOptionViewModel> Models { get; } = [];

    public ObservableCollection<TranscriptSegmentViewModel> Segments { get; } = [];

    public IReadOnlyList<TranscriptExportFormat> ExportFormats { get; } = Enum.GetValues<TranscriptExportFormat>();

    public IReadOnlyList<LanguageOption> Languages { get; } =
    [
        new("auto", "Auto detect"),
        new("en", "English"),
    ];

    public bool IsBusy => IsTranscribing || IsDownloading;

    public bool HasTranscript => Transcript is not null;

    public bool HasSegments => Segments.Count > 0;

    public bool CanDownload => SelectedModel is { IsInstalled: false } && !IsBusy;

    public bool CanDelete => SelectedModel is { IsInstalled: true } && !IsBusy;

    public bool CanTranscribe => recording is not null && SelectedModel is { IsInstalled: true } && !IsBusy;

    public bool CanCancel => IsBusy;

    public string TranscriptSummary => Transcript is null
        ? "No transcript yet"
        : $"{Transcript.Segments.Count} segments · {Transcript.Status}";

    public bool HasSearchResults => Segments.Any(segment => segment.IsMatch);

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
        await DownloadModelCoreAsync(SelectedModel);
    }

    [RelayCommand]
    private async Task DownloadModelRowAsync(ModelOptionViewModel? model)
    {
        await DownloadModelCoreAsync(model);
    }

    private async Task DownloadModelCoreAsync(ModelOptionViewModel? model)
    {
        if (model is not { IsInstalled: false } || IsBusy)
        {
            return;
        }

        var targetRecording = recording;
        var selected = model.Model;
        var selectedDisplayName = model.DisplayName;
        downloadOperation = new CancellationTokenSource();
        IsDownloading = true;
        IsProgressIndeterminate = true;
        ProgressValue = 0;
        ErrorMessage = null;
        StatusMessage = $"Downloading {selectedDisplayName}…";
        NotifyDerivedProperties();

        try
        {
            var progress = new Progress<ModelDownloadProgress>(value =>
            {
                IsProgressIndeterminate = value.Fraction is null;
                ProgressValue = value.Fraction ?? 0;
                StatusMessage = value.TotalBytes is > 0
                    ? $"Downloading {selectedDisplayName} · {value.Fraction:P0}"
                    : $"Downloading {selectedDisplayName} · {FormatBytes(value.BytesReceived)}";
            });
            await modelManager.DownloadAsync(selected, progress, downloadOperation.Token);
            var preferred = recording == targetRecording
                ? selected
                : SelectedModel?.Model ?? selected;
            RefreshModels(preferred);
            if (recording == targetRecording)
            {
                StatusMessage = $"{selectedDisplayName} is installed.";
            }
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
            downloadOperation.Dispose();
            downloadOperation = null;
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
    private async Task DeleteModelRowAsync(ModelOptionViewModel? model)
    {
        if (model is not { IsInstalled: true } || IsBusy)
        {
            return;
        }

        await modelManager.DeleteAsync(model.Model);
        RefreshModels(SelectedModel?.Model ?? model.Model);
        StatusMessage = $"{model.DisplayName} was removed.";
        NotifyDerivedProperties();
    }

    [RelayCommand]
    private void UseRecommendedModel()
    {
        var recommended = modelManager.GetRecommendedModel(accelerationManager.Probe().SelectedBackend);
        SelectedModel = Models.FirstOrDefault(model => model.Model == recommended) ?? SelectedModel;
    }

    [RelayCommand]
    private async Task TranscribeAsync()
    {
        if (!CanTranscribe || recording is null || SelectedModel is null)
        {
            return;
        }

        // Captured once, up front: `recording` is a mutable field that LoadRecordingAsync can reassign
        // (or null out) if the user switches recordings while this transcription is still awaiting I/O.
        // Everything below must use these locals, not the field, once execution can be interleaved.
        var recordingId = recording.Metadata.Id;
        var recordingDirectory = recording.DirectoryPath;

        transcriptionOperation = new CancellationTokenSource();
        IsTranscribing = true;
        IsProgressIndeterminate = true;
        ProgressValue = 0;
        ErrorMessage = null;
        StatusMessage = "Preparing transcription…";
        NotifyDerivedProperties();

        try
        {
            var metadata = recording.Metadata;
            var isImported = metadata.ImportedAudio is not null;
            var microphonePath = isImported ? recording.MixPath : ResolveSourcePath(recording.DirectoryPath, metadata.Microphone.File);
            var computerPath = !isImported
                ? ResolveSourcePath(recording.DirectoryPath, metadata.ComputerAudio.File)
                : null;
            var request = new TranscriptionRequest(
                recordingId,
                recordingDirectory,
                microphonePath,
                computerPath,
                recording.Duration,
                SelectedModel.Model,
                SelectedLanguage,
                isImported ? TranscriptSource.Imported : TranscriptSource.You,
                GpuDeviceIndex,
                ThreadCount,
                UseFlashAttention);
            var progress = new Progress<TranscriptionProgress>(value =>
            {
                IsProgressIndeterminate = value.Fraction is null;
                ProgressValue = value.Fraction ?? 0;
                StatusMessage = $"Track {value.TrackNumber} of {value.TrackCount} · {value.Source} · {value.Message}";
            });

            var generated = await transcriptionEngine.TranscribeAsync(request, progress, transcriptionOperation.Token);
            await transcriptRepository.SaveAsync(recordingDirectory, generated, transcriptionOperation.Token);

            // The user may have switched to a different recording while this awaited; only reflect the
            // result in the UI if the recording this transcription was for is still the one loaded. The
            // transcript is already correctly saved to `recordingDirectory` above regardless.
            if (recording?.Metadata.Id == recordingId)
            {
                Transcript = generated;
                StatusMessage = generated.Status == TranscriptStatus.Complete
                    ? "Transcription complete"
                    : "Transcription completed partially. See the reported source error.";
                ErrorMessage = generated.Errors.Count == 0 ? null : string.Join(Environment.NewLine, generated.Errors);
            }
        }
        catch (OperationCanceledException)
        {
            if (recording?.Metadata.Id == recordingId)
            {
                StatusMessage = "Transcription canceled. The existing transcript was preserved.";
            }
        }
        catch (Exception exception)
        {
            if (recording?.Metadata.Id == recordingId)
            {
                ErrorMessage = $"Transcription failed: {exception.Message}";
                StatusMessage = "Transcription failed. The recording and existing transcript are safe.";
            }

            logger.LogError(exception, "Transcription failed for recording {RecordingId}", recordingId);
        }
        finally
        {
            transcriptionOperation.Dispose();
            transcriptionOperation = null;
            IsTranscribing = false;
            IsProgressIndeterminate = false;
            NotifyDerivedProperties();
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        transcriptionOperation?.Cancel();
        downloadOperation?.Cancel();
    }

    [RelayCommand]
    private void SeekSegment(TranscriptSegmentViewModel? segment)
    {
        if (segment is null)
        {
            return;
        }

        playbackService.Seek(segment.Segment.Start);
        SelectedTranscriptSegment = segment;
    }

    [RelayCommand]
    private async Task SaveTranscriptAsync()
    {
        if (Transcript is null || recording is null)
        {
            return;
        }

        try
        {
            Transcript.Edited = Segments.Any(segment => segment.HasEdit);
            await transcriptRepository.SaveAsync(recording.DirectoryPath, Transcript);
            StatusMessage = Transcript.Edited ? "Transcript edits saved." : "Transcript saved.";
            OnPropertyChanged(nameof(TranscriptSummary));
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Transcript could not be saved: {exception.Message}";
            logger.LogError(exception, "Saving the transcript for {RecordingId} failed", recording.Metadata.Id);
        }
    }

    [RelayCommand]
    private void CopyTranscript()
    {
        if (Transcript is null)
        {
            return;
        }

        CopyToClipboard(
            TranscriptExporter.FormatText(Transcript, includeTimestamps: true),
            "Transcript copied with timestamps.");
    }

    [RelayCommand]
    private void CopyPlainText()
    {
        if (Transcript is null)
        {
            return;
        }

        CopyToClipboard(
            TranscriptExporter.FormatText(Transcript, includeTimestamps: false),
            "Plain transcript copied.");
    }

    private void CopyToClipboard(string text, string successMessage)
    {
        try
        {
            clipboardService.SetText(text);
            StatusMessage = successMessage;
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
            logger.LogWarning(exception, "Copying transcript text to the clipboard failed");
        }
    }

    [RelayCommand]
    private async Task ExportTranscriptAsync()
    {
        if (Transcript is null || recording is null)
        {
            return;
        }

        var suggestedName = SanitizeFileName(recording.DisplayName) + "-transcript";
        var destination = dialogService.ChooseTranscriptExport(suggestedName, SelectedExportFormat);
        if (destination is null)
        {
            return;
        }

        try
        {
            await transcriptExporter.ExportAsync(
                Transcript,
                SelectedExportFormat,
                recording.DisplayName,
                recording.Metadata.CreatedAt,
                destination);
            StatusMessage = $"Transcript exported to {destination}";
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Transcript could not be exported: {exception.Message}";
            logger.LogError(exception, "Exporting the transcript for {RecordingId} failed", recording.Metadata.Id);
        }
    }

    [RelayCommand]
    private void NextSearchResult() => MoveSearchResult(1);

    [RelayCommand]
    private void PreviousSearchResult() => MoveSearchResult(-1);

    public void Dispose()
    {
        transcriptionOperation?.Cancel();
        transcriptionOperation?.Dispose();
        transcriptionOperation = null;
        downloadOperation?.Cancel();
        downloadOperation?.Dispose();
        downloadOperation = null;
        GC.SuppressFinalize(this);
    }

    partial void OnSelectedModelChanged(ModelOptionViewModel? value)
    {
        _ = value;
        NotifyDerivedProperties();
    }

    partial void OnTranscriptChanged(Transcript? value)
    {
        Segments.Clear();
        if (value is not null)
        {
            foreach (var segment in value.Segments)
            {
                Segments.Add(new TranscriptSegmentViewModel(segment));
            }
        }

        ApplySearch();
        OnPropertyChanged(nameof(HasTranscript));
        OnPropertyChanged(nameof(HasSegments));
        OnPropertyChanged(nameof(TranscriptSummary));
    }

    partial void OnSearchTextChanged(string value)
    {
        _ = value;
        ApplySearch();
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

    public void RefreshModelsForSettings() =>
        RefreshModels(SelectedModel?.Model ?? TranscriptionModel.SmallEn);

    private void RefreshModels(TranscriptionModel preferred)
    {
        var recommended = modelManager.GetRecommendedModel(accelerationManager.Probe().SelectedBackend);
        Models.Clear();
        foreach (var descriptor in modelManager.GetModels())
        {
            Models.Add(new ModelOptionViewModel(descriptor, descriptor.Model == recommended));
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
        OnPropertyChanged(nameof(HasSearchResults));
    }

    private void ApplySearch()
    {
        var query = SearchText.Trim();
        foreach (var segment in Segments)
        {
            segment.IsMatch = query.Length > 0 && segment.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase);
            segment.IsCurrentMatch = false;
        }

        var first = Segments.FirstOrDefault(segment => segment.IsMatch);
        if (first is not null)
        {
            first.IsCurrentMatch = true;
            SelectedTranscriptSegment = first;
        }

        var count = Segments.Count(segment => segment.IsMatch);
        SearchStatus = query.Length == 0 ? string.Empty : $"{count} match{(count == 1 ? string.Empty : "es")}";
        OnPropertyChanged(nameof(HasSearchResults));
    }

    private void MoveSearchResult(int direction)
    {
        var matches = Segments.Where(segment => segment.IsMatch).ToArray();
        if (matches.Length == 0)
        {
            return;
        }

        var current = Array.FindIndex(matches, segment => segment.IsCurrentMatch);
        var next = current < 0 ? 0 : (current + direction + matches.Length) % matches.Length;
        foreach (var match in matches)
        {
            match.IsCurrentMatch = false;
        }

        matches[next].IsCurrentMatch = true;
        SelectedTranscriptSegment = matches[next];
    }

    private static string? ResolveSourcePath(string directory, string? fileName) =>
        string.IsNullOrWhiteSpace(fileName) ? null : Path.Combine(directory, fileName);

    public static string FormatBytes(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / (1024d * 1024 * 1024):0.0} GB",
        >= 1024L * 1024 => $"{bytes / (1024d * 1024):0.0} MB",
        _ => $"{bytes / 1024d:0.0} KB",
    };

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var characters = value.Select(character => invalid.Contains(character) ? '-' : character).ToArray();
        return new string(characters).Trim();
    }
}

public sealed record LanguageOption(string Code, string DisplayName);
