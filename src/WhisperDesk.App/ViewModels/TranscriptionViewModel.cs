using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WhisperDesk.App.Controls;
using WhisperDesk.App.Services;
using WhisperDesk.Audio.Playback;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Speakers;
using WhisperDesk.Transcription.Speech;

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
    ISpeakerModelManager speakerModelManager,
    ISpeechModelManager speechModelManager,
    ISpeakerReidentifier speakerReidentifier,
    ILogger<TranscriptionViewModel> logger,
    // Optional: the same pipeline the batch queue runs. Without one the view model builds its own from
    // the services it already has, so there is only ever one implementation of "transcribe a recording".
    ITranscriptionJobRunner? jobRunner = null,
    // Optional: without one the speaker panel offers no "Remember this voice".
    IVoiceRememberService? voiceRememberService = null) : ObservableObject, IDisposable
{
    private readonly ITranscriptionJobRunner runner = jobRunner
        ?? new TranscriptionJobRunner(transcriptionEngine, transcriptRepository, speakerModelManager, speechModelManager);

    private CancellationTokenSource? transcriptionOperation;
    private CancellationTokenSource? downloadOperation;
    private DownloadTarget activeDownload;
    private TranscriptionModel? downloadingModel;
    private CancellationTokenSource? reidentifyOperation;
    private CancellationTokenSource? rememberVoiceOperation;

    // What the transcript looked like when it was last loaded or saved, to tell unsaved edits apart.
    private Dictionary<string, (string Text, string? SpeakerId)> savedSegments = new(StringComparer.Ordinal);
    private Dictionary<string, string> savedSpeakerNames = new(StringComparer.Ordinal);
    private RecordingCatalogItem? recording;
    private bool lastProgressWasSpeakerIdentification;
    private bool isApplyingTurnEdit;
    private bool suppressSpeakerRebuild;
    private readonly Dictionary<string, string?> generatedSpeakerIdsBySegmentId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> generatedSpeakerNamesById = new(StringComparer.Ordinal);

    // Playback-follow state. segmentsByStart is the Segments collection ordered by start time (stable),
    // rebuilt whenever the transcript changes, so the playing row can be found by binary search on
    // every UI tick. turnBySegmentId is rebuilt with the turns.
    private TranscriptSegmentViewModel[] segmentsByStart = [];
    private readonly Dictionary<string, SpeakerTurnViewModel> turnBySegmentId = new(StringComparer.Ordinal);
    private TimeSpan lastPlaybackPosition;
    private bool isPlaybackActive;

    // Whether the playing-row highlight is live for this transcript: true once audio has played (or a
    // timestamp was clicked) since the transcript loaded, so merely opening a recording does not
    // highlight its first row.
    private bool playbackEngaged;

    /// <summary>
    /// Raised after a transcript edit is successfully persisted, so <see cref="MainWindowViewModel"/>
    /// can re-index this recording's transcript text without polling or re-reading the file itself.
    /// Transcription completion is already observed separately through the <see cref="Transcript"/>
    /// property change.
    /// </summary>
    public event EventHandler? TranscriptSaved;

    /// <summary>
    /// Raised once a <see cref="TranscribeCommand"/> run finishes (not cancelled, not faulted) and
    /// produces a transcript with at least one segment. A load or a save must not raise this; it is
    /// how <see cref="MainWindowViewModel"/> knows to jump to the Transcript tab for a fresh result.
    /// </summary>
    public event EventHandler? TranscriptionCompleted;

    /// <summary>
    /// Raised when the playing paragraph or segment changes, or is re-resolved after the turns were
    /// rebuilt. The view follows it with a scroll while <see cref="IsFollowingPlayback"/> is true and
    /// audio is playing. Never raised per tick, only when the playing row actually changes.
    /// </summary>
    public event EventHandler? PlayingRowChanged;

    /// <summary>Raised by <see cref="ResumeFollowingCommand"/> so the view scrolls the playing row into view now.</summary>
    public event EventHandler? ScrollToPlayingRequested;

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

    /// <summary>"Identify speakers again" is running (it never runs Whisper).</summary>
    [ObservableProperty]
    private bool isReidentifying;

    /// <summary>"Remember this voice" is fingerprinting a speaker (a short local embedding pass).</summary>
    [ObservableProperty]
    private bool isRememberingVoice;

    /// <summary>A recording is being captured; set by <see cref="MainWindowViewModel"/>. Speaker identification never runs during capture.</summary>
    [ObservableProperty]
    private bool isCaptureActive;

    /// <summary>
    /// A batch-queue item is transcribing right now (any recording). It is deliberately not part of
    /// <see cref="IsBusy"/>: recording wins over queued work, so it must never block the Record button.
    /// It does stop a second Whisper run from starting here.
    /// </summary>
    [ObservableProperty]
    private bool isQueueTranscribing;

    /// <summary>The open recording's place in the batch queue (queued or transcribing), or null when it is not in it.</summary>
    [ObservableProperty]
    private QueueItemState? openRecordingQueueState;

    /// <summary>The open recording's queued run progress (0..1), or null while unknown.</summary>
    [ObservableProperty]
    private double? queueProgress;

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

    /// <summary>The replacement for <see cref="SearchText"/>, used by the Replace/Replace all commands.</summary>
    [ObservableProperty]
    private string replaceText = string.Empty;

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

    [ObservableProperty]
    private bool identifySpeakers;

    [ObservableProperty]
    private int expectedSpeakerCount;

    [ObservableProperty]
    private double speakerMatchThreshold = TranscriptionRequest.DefaultSpeakerMatchThreshold;

    [ObservableProperty]
    private bool isSpeakerView = true;

    [ObservableProperty]
    private double transcriptFontSize = 15;

    [ObservableProperty]
    private bool showTimestamps = true;

    /// <summary>The turn that contains <see cref="SelectedTranscriptSegment"/>, kept in step with search/seek selection so the transcript reading view can highlight it.</summary>
    [ObservableProperty]
    private SpeakerTurnViewModel? selectedTurn;

    /// <summary>
    /// Whether the reading view keeps the playing row in view. Cleared by <see cref="PauseFollowing"/>
    /// when the user scrolls by hand, set again by <see cref="ResumeFollowingCommand"/> or a seek.
    /// </summary>
    [ObservableProperty]
    private bool isFollowingPlayback = true;

    /// <summary>The paragraph the Speakers view highlights as playing, or null before playback reaches the first segment.</summary>
    public SpeakerTurnViewModel? PlayingTurn { get; private set; }

    /// <summary>The segment the Segments view highlights as playing, or null before playback reaches the first segment.</summary>
    public TranscriptSegmentViewModel? PlayingSegment { get; private set; }

    /// <summary>Whether audio is playing right now, as last reported by <see cref="UpdatePlaybackPosition"/>.</summary>
    public bool IsPlaybackActive => isPlaybackActive;

    /// <summary>Shows the floating "Back to playing" button: the user scrolled away from a playing row.</summary>
    public bool IsBackToPlayingVisible => PlayingSegment is not null && !IsFollowingPlayback && isPlaybackActive;

    public ObservableCollection<ModelOptionViewModel> Models { get; } = [];

    /// <summary>
    /// The installed subset of <see cref="Models"/> (same row instances), kept in sync by
    /// <c>RefreshModels</c>. The per-recording Local transcription card lists only these.
    /// </summary>
    public ObservableCollection<ModelOptionViewModel> InstalledModels { get; } = [];

    public bool HasInstalledModels => InstalledModels.Count > 0;

    public bool HasNoInstalledModels => InstalledModels.Count == 0;

    /// <summary>
    /// The model the user last chose (or the saved default), as opposed to <see cref="SelectedModel"/>,
    /// which may temporarily be an installed fallback so Transcribe works. This is what gets saved as the
    /// default, so a fallback never overwrites the owner's configured choice.
    /// </summary>
    public TranscriptionModel? DefaultModel => defaultModel;

    private TranscriptionModel? defaultModel;

    private bool applyingFallback;

    /// <summary>
    /// The Model combo on the Local transcription card: the selected model when it is installed, otherwise
    /// nothing. The card never lists an uninstalled model, and a null the combo writes back while its list
    /// is being rebuilt is ignored so it can never clear <see cref="SelectedModel"/>.
    /// </summary>
    public ModelOptionViewModel? CardModel
    {
        get => SelectedModel is { IsInstalled: true } installed ? installed : null;
        set
        {
            if (value is { IsInstalled: true })
            {
                SelectedModel = value;
            }

            OnPropertyChanged();
        }
    }

    /// <summary>
    /// When the selected model is not installed, selects an installed one so Transcribe works: the saved
    /// default if it is installed, otherwise the first installed model. Does nothing when no model is
    /// installed or the selection is already installed. The change is not recorded as the user's default
    /// choice (<see cref="DefaultModel"/>). Call it when the card is about to be used (the main window does so after
    /// opening a recording and when Settings closes), not while Settings is open, so picking a not-yet-downloaded default there is never undone.
    /// </summary>
    public void EnsureInstalledSelection()
    {
        if (SelectedModel is { IsInstalled: true } || InstalledModels.Count == 0)
        {
            return;
        }

        var fallback = InstalledModels.FirstOrDefault(item => item.Model == defaultModel) ?? InstalledModels[0];
        applyingFallback = true;
        try
        {
            SelectedModel = fallback;
        }
        finally
        {
            applyingFallback = false;
        }
    }

    public ObservableCollection<TranscriptSegmentViewModel> Segments { get; } = [];

    public ObservableCollection<SpeakerViewModel> Speakers { get; } = [];

    public ObservableCollection<SpeakerTurnViewModel> Turns { get; } = [];

    public IReadOnlyList<TranscriptExportFormat> ExportFormats { get; } = Enum.GetValues<TranscriptExportFormat>();

    public IReadOnlyList<SpeakerCountOption> SpeakerCountOptions { get; } =
    [
        new(0, "Auto"),
        new(1, "1"),
        new(2, "2"),
        new(3, "3"),
        new(4, "4"),
        new(5, "5"),
        new(6, "6"),
        new(7, "7"),
        new(8, "8"),
    ];

    public IReadOnlyList<LanguageOption> Languages { get; } =
    [
        new("auto", "Auto detect"),
        new("en", "English"),
    ];

    public bool IsBusy => IsTranscribing || IsDownloading || IsReidentifying || IsRememberingVoice;

    public bool HasTranscript => Transcript is not null;

    public bool HasSegments => Segments.Count > 0;

    /// <summary>The transcript reading pane's empty-state visibility, the inverse of <see cref="HasSegments"/>.</summary>
    public bool IsTranscriptEmpty => !HasSegments;

    /// <summary><see cref="TranscriptFontSize"/> formatted for the "A− 15 A+" font-size control.</summary>
    public string FontSizeLabel => $"{TranscriptFontSize:0}";

    public bool CanDownload => SelectedModel is { IsInstalled: false } && !IsBusy;

    public bool CanDelete => SelectedModel is { IsInstalled: true } && !IsBusy;

    public bool CanTranscribe =>
        recording is not null &&
        SelectedModel is { IsInstalled: true } &&
        !IsBusy &&
        !IsQueueTranscribing &&
        !IsOpenRecordingInQueue;

    /// <summary>The open recording is waiting in, or being transcribed by, the batch queue, so it must not be started a second time.</summary>
    public bool IsOpenRecordingInQueue => OpenRecordingQueueState is not null;

    /// <summary>The batch queue is transcribing the open recording right now (the card shows it as in progress).</summary>
    public bool IsOpenRecordingQueueRunning => OpenRecordingQueueState == QueueItemState.Transcribing;

    /// <summary>The queued run has started but has not reported a fraction yet.</summary>
    public bool IsQueueProgressIndeterminate => IsOpenRecordingQueueRunning && QueueProgress is null;

    /// <summary>What the card's progress strip says while the queue works on the open recording.</summary>
    public string QueueStatusMessage => OpenRecordingQueueState switch
    {
        QueueItemState.Transcribing => "Transcribing in the batch queue…",
        QueueItemState.Queued => "Waiting in the batch queue.",
        _ => string.Empty,
    };

    /// <summary>
    /// Told by <see cref="MainWindowViewModel"/> whenever the batch queue changes: whether any item is
    /// transcribing, and the state and progress of the recording that is open here.
    /// </summary>
    public void SetQueueContext(bool queueTranscribing, QueueItemState? openState, double? fraction)
    {
        var state = openState is QueueItemState.Queued or QueueItemState.Transcribing ? openState : null;
        var progress = state == QueueItemState.Transcribing ? fraction : null;
        var stateChanged = IsQueueTranscribing != queueTranscribing || OpenRecordingQueueState != state;
        var progressChanged = QueueProgress != progress;
        if (!stateChanged && !progressChanged)
        {
            return;
        }

        IsQueueTranscribing = queueTranscribing;
        OpenRecordingQueueState = state;
        QueueProgress = progress;
        if (stateChanged)
        {
            NotifyDerivedProperties();
        }
        else
        {
            // Only the percentage moved: refresh what shows it, not everything the card derives.
            OnPropertyChanged(nameof(StatusChip));
            OnPropertyChanged(nameof(StatusChipText));
            OnPropertyChanged(nameof(IsQueueProgressIndeterminate));
        }
    }

    /// <summary>
    /// The batch queue finished a transcript for the recording that is open here and has already saved
    /// it: show it, exactly as a transcription started from this view would. Ignored for any other recording.
    /// </summary>
    public void AdoptQueuedTranscript(string recordingId, Transcript generated)
    {
        ArgumentNullException.ThrowIfNull(generated);
        if (recording is null || !string.Equals(recording.Metadata.Id, recordingId, StringComparison.Ordinal))
        {
            return;
        }

        Transcript = generated;
        ErrorMessage = generated.Errors.Count == 0 ? null : string.Join(Environment.NewLine, generated.Errors);
        StatusMessage = generated.Status == TranscriptStatus.Complete
            ? "Transcription complete"
            : "Transcription completed partially. See the reported source error.";
        RunNote = generated.Status == TranscriptStatus.Complete ? null : StatusMessage;
        NotifyDerivedProperties();
        if (generated.Segments.Count > 0)
        {
            TranscriptionCompleted?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool CanCancel => IsBusy;

    public string TranscriptSummary => Transcript is null
        ? "No transcript yet"
        : $"{Transcript.Segments.Count} segments · {Transcript.Status}";

    // ---- The completed-recording "Local transcription" card ----------------------------------------------

    /// <summary>The card's status chip: "Done · 5m 09s in 48s on Vulkan", "Transcribing 62%" or "Not transcribed".</summary>
    public RowChip StatusChip => OpenRecordingQueueState switch
    {
        QueueItemState.Transcribing => TranscriptionStatusText.Chip(true, QueueProgress, Transcript),
        QueueItemState.Queued => new RowChip("Queued", RowChipKind.Accent),
        _ => TranscriptionStatusText.Chip(
            IsTranscribing,
            IsTranscribing && !IsProgressIndeterminate ? ProgressValue : null,
            Transcript),
    };

    public string StatusChipText => StatusChip.Text;

    public RowChipKind StatusChipKind => StatusChip.Kind;

    /// <summary>The chosen model is not on disk, so the card offers to download it instead of transcribing.</summary>
    public bool IsSelectedModelMissing => SelectedModel is { IsInstalled: false };

    /// <summary>Primary "Download model": missing model and no transcript to open.</summary>
    public bool ShowPrimaryDownload => IsSelectedModelMissing && !HasTranscript && !IsBusy;

    /// <summary>Secondary "Download model": missing model next to an existing transcript's "Open transcript".</summary>
    public bool ShowSecondaryDownload => IsSelectedModelMissing && HasTranscript && !IsBusy;

    /// <summary>Primary "Transcribe": a usable model and no transcript yet.</summary>
    public bool ShowTranscribeAction => !IsSelectedModelMissing && !HasTranscript && !IsBusy;

    /// <summary>"Re-transcribe" beside "Open transcript".</summary>
    public bool ShowRetranscribeAction => !IsSelectedModelMissing && HasTranscript && !IsBusy;

    /// <summary>"Open transcript ›": a transcript exists.</summary>
    public bool ShowOpenTranscriptAction => HasTranscript && !IsBusy;

    /// <summary>Speaker identification only needs 2+ speakers' worth of clustering when it is not a fixed single speaker.</summary>
    public bool IsSpeakerCountAuto => ExpectedSpeakerCount == 0;

    /// <summary>The match-sensitivity slider applies only to automatic speaker counting.</summary>
    public bool CanAdjustMatchSensitivity => IdentifySpeakers && IsSpeakerCountAuto;

    public string MatchSensitivityLabel => string.Create(
        System.Globalization.CultureInfo.InvariantCulture, $"Match sensitivity {SpeakerMatchThreshold:0.00}");

    /// <summary>
    /// One muted line when an optional model the next run would use is missing (speaker identification is
    /// on but its models are not installed, or silence detection is not installed); empty otherwise.
    /// </summary>
    public string MissingModelsNote => TranscriptionStatusText.MissingModelsNote(
        IdentifySpeakers && !SingleSpeakerAssignment.Applies(ExpectedSpeakerCount) && !AreSpeakerModelsInstalled,
        !IsSpeechModelInstalled);

    public bool HasMissingModelsNote => MissingModelsNote.Length > 0;

    /// <summary>What the last run reported beyond "complete" (skipped speaker identification, partial result, cancel); null otherwise.</summary>
    [ObservableProperty]
    private string? runNote;

    public bool HasSearchResults => Segments.Any(segment => segment.IsMatch);

    /// <summary>The text the rows highlight: <see cref="SearchText"/> trimmed, exactly as <c>ApplySearch</c> matches it.</summary>
    public string SearchQuery => SearchText.Trim();

    /// <summary>The find row's counter: "2 of 4" with a current match, "No matches", or empty with no search text.</summary>
    [ObservableProperty]
    private string searchCounter = string.Empty;

    /// <summary>Whether there is something to replace: a non-empty search with at least one match (and the original text is not on show).</summary>
    public bool CanReplace => !IsShowingOriginal && SearchText.Trim().Length > 0 && HasSearchResults;

    // ---- View original --------------------------------------------------------------------------------

    /// <summary>
    /// Renders every row from <c>OriginalText</c>, read-only: editing, replace and Save edits are disabled
    /// until it is turned off again. Reset whenever a transcript is loaded.
    /// </summary>
    [ObservableProperty]
    private bool isShowingOriginal;

    /// <summary>Some segment's <c>Text</c> differs from its <c>OriginalText</c>.</summary>
    public bool HasEdits => Segments.Any(segment => segment.HasEdit);

    /// <summary>The amber chip is offered when there are edits to look behind, and stays while the original is showing.</summary>
    public bool ShowViewOriginalChip => HasEdits || IsShowingOriginal;

    public string ViewOriginalChipText => IsShowingOriginal ? "Showing original · back to edited" : "Edited · view original";

    /// <summary>The transcript can be changed: there is one and the original text is not on show.</summary>
    public bool CanEditTranscript => HasTranscript && !IsShowingOriginal;

    public bool AreSpeakerModelsInstalled => speakerModelManager.IsInstalled;

    public string SpeakerModelsStateLabel => AreSpeakerModelsInstalled
        ? "Speaker models installed"
        : $"Speaker models not installed · {FormatBytes(speakerModelManager.ApproximateSizeBytes)}";

    public bool CanDownloadSpeakerModels => !AreSpeakerModelsInstalled && !IsBusy;

    public bool CanRemoveSpeakerModels => AreSpeakerModelsInstalled && !IsBusy;

    public bool IsSpeechModelInstalled => speechModelManager.IsInstalled;

    public string SpeechModelStateLabel => IsSpeechModelInstalled
        ? "Silence detection model installed"
        : $"Silence detection model not installed · {FormatBytes(speechModelManager.ApproximateSizeBytes)}";

    /// <summary>The completed-recording footer's right-hand note on silence gating.</summary>
    public string GatingStatusText => IsSpeechModelInstalled
        ? "Silence gating on · hallucination cleanup on"
        : "Silence gating off — model not installed";

    public bool CanDownloadSpeechModel => !IsSpeechModelInstalled && !IsBusy;

    public bool CanRemoveSpeechModel => IsSpeechModelInstalled && !IsBusy;

    /// <summary>The inverse of <see cref="IsSpeakerView"/>, for the Segments panel's Visibility binding.</summary>
    public bool IsSegmentsView => !IsSpeakerView;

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
        RunNote = null;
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
        BeginDownload(DownloadTarget.WhisperModel, selected);
        IsProgressIndeterminate = true;
        ProgressValue = 0;
        ErrorMessage = null;
        StatusMessage = $"Downloading {selectedDisplayName}…";
        NotifyDerivedProperties();

        try
        {
            var progress = new Progress<ModelDownloadProgress>(CreateDownloadProgressHandler(selectedDisplayName));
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
            EndDownload();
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
    private async Task DownloadSpeakerModelsAsync()
    {
        if (!CanDownloadSpeakerModels)
        {
            return;
        }

        downloadOperation = new CancellationTokenSource();
        BeginDownload(DownloadTarget.SpeakerModels);
        IsProgressIndeterminate = true;
        ProgressValue = 0;
        ErrorMessage = null;
        StatusMessage = "Downloading speaker models…";
        NotifyDerivedProperties();

        try
        {
            var progress = new Progress<ModelDownloadProgress>(CreateDownloadProgressHandler("speaker models"));
            await speakerModelManager.DownloadAsync(progress, downloadOperation.Token);
            StatusMessage = "Speaker models installed.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Speaker model download canceled.";
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Speaker model download failed: {exception.Message}";
            StatusMessage = "Speaker model download failed. You can retry.";
            logger.LogError(exception, "Speaker model download failed");
        }
        finally
        {
            downloadOperation.Dispose();
            downloadOperation = null;
            EndDownload();
            NotifyDerivedProperties();
        }
    }

    [RelayCommand]
    private async Task RemoveSpeakerModelsAsync()
    {
        if (!CanRemoveSpeakerModels)
        {
            return;
        }

        await speakerModelManager.DeleteAsync();
        StatusMessage = "Speaker models removed.";
        NotifyDerivedProperties();
    }

    [RelayCommand]
    private async Task DownloadSpeechModelAsync()
    {
        if (!CanDownloadSpeechModel)
        {
            return;
        }

        downloadOperation = new CancellationTokenSource();
        BeginDownload(DownloadTarget.SpeechModel);
        IsProgressIndeterminate = true;
        ProgressValue = 0;
        ErrorMessage = null;
        StatusMessage = "Downloading silence detection model…";
        NotifyDerivedProperties();

        try
        {
            var progress = new Progress<ModelDownloadProgress>(CreateDownloadProgressHandler("silence detection model"));
            await speechModelManager.DownloadAsync(progress, downloadOperation.Token);
            StatusMessage = "Silence detection model installed.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Silence detection model download canceled.";
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Silence detection model download failed: {exception.Message}";
            StatusMessage = "Silence detection model download failed. You can retry.";
            logger.LogError(exception, "Silence detection model download failed");
        }
        finally
        {
            downloadOperation.Dispose();
            downloadOperation = null;
            EndDownload();
            NotifyDerivedProperties();
        }
    }

    [RelayCommand]
    private async Task RemoveSpeechModelAsync()
    {
        if (!CanRemoveSpeechModel)
        {
            return;
        }

        await speechModelManager.DeleteAsync();
        StatusMessage = "Silence detection model removed.";
        NotifyDerivedProperties();
    }

    [RelayCommand]
    private void AddSpeaker() => CreateManualSpeaker(TranscriptSource.Computer);

    /// <summary>Adds a hand-made speaker (id <c>manual-N</c>, the next free "Speaker N" name) to the transcript and the panel.</summary>
    private SpeakerViewModel? CreateManualSpeaker(TranscriptSource source)
    {
        if (Transcript is null)
        {
            return null;
        }

        var manualNumber = 1;
        while (Transcript.Speakers.Any(speaker => string.Equals(speaker.Id, $"manual-{manualNumber}", StringComparison.Ordinal)))
        {
            manualNumber++;
        }

        var speaker = new TranscriptSpeaker
        {
            Id = $"manual-{manualNumber}",
            Name = TranscriptSpeakers.NextSpeakerName(Transcript),
            Source = source,
        };
        Transcript.Speakers.Add(speaker);
        var speakerViewModel = new SpeakerViewModel(speaker) { ColorIndex = Speakers.Count };
        speakerViewModel.NameChanged += OnSpeakerNameChanged;
        Speakers.Add(speakerViewModel);
        return speakerViewModel;
    }

    /// <summary>
    /// Splits a wrongly merged speaker: adds a new speaker on the same source and, when the selected
    /// paragraph belongs to <paramref name="speaker"/>, moves that paragraph's segments to it. Only each
    /// segment's <c>SpeakerId</c> changes (the same edit the Segments view's speaker picker makes), never
    /// its text, <c>OriginalText</c> or timings. The microphone speaker cannot be split.
    /// </summary>
    [RelayCommand]
    private void SplitSpeaker(SpeakerViewModel? speaker)
    {
        if (Transcript is null || speaker is null || !speaker.CanSplit)
        {
            return;
        }

        var created = CreateManualSpeaker(speaker.Speaker.Source);
        if (created is null)
        {
            return;
        }

        var turn = SelectedTurn;
        var moved = 0;
        if (turn is not null && string.Equals(turn.SpeakerId, speaker.Id, StringComparison.Ordinal))
        {
            var ids = turn.Turn.Segments.Select(segment => segment.Id).ToHashSet(StringComparer.Ordinal);
            suppressSpeakerRebuild = true;
            try
            {
                foreach (var segment in Segments.Where(segment => ids.Contains(segment.Id)))
                {
                    segment.SpeakerId = created.Id;
                    moved++;
                }
            }
            finally
            {
                suppressSpeakerRebuild = false;
            }

            RebuildTurns();
            ApplySearch();
        }

        StatusMessage = moved > 0
            ? $"Moved {moved} segment{(moved == 1 ? string.Empty : "s")} to {created.Name}. Choose Save edits to keep it."
            : $"Added {created.Name}. Choose Save edits to keep it.";
    }

    /// <summary>
    /// Whether "Remember this voice" can run for <paramref name="speaker"/> right now: never during capture
    /// or other work, never for the microphone's "You", and only once the speaker has a real name.
    /// </summary>
    private bool CanRememberVoice(SpeakerViewModel? speaker) =>
        voiceRememberService is not null
        && speaker is not null
        && Transcript is not null
        && !IsCaptureActive
        && !IsBusy
        && !IsQueueTranscribing
        && voiceRememberService.GetBlockedReason(speaker.Speaker) is null;

    /// <summary>
    /// Saves <paramref name="speaker"/>'s voice fingerprint under their current name, so later transcripts
    /// can name them automatically. Uses the centroid kept from diarization when the speaker's segments are
    /// unchanged, otherwise fingerprints the speaker's segment ranges in the source track (local, off the
    /// UI thread, cancellable). Never changes the transcript.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRememberVoice))]
    private async Task RememberVoiceAsync(SpeakerViewModel? speaker)
    {
        if (!CanRememberVoice(speaker) || speaker is null || Transcript is null || voiceRememberService is null)
        {
            return;
        }

        var current = Transcript;
        var recordingDirectory = recording?.DirectoryPath ?? string.Empty;
        var audioPath = TryGetSpeakerTrackPath(speaker.Speaker.Source);
        var request = new VoiceRememberRequest(
            current,
            speaker.Id,
            recordingDirectory,
            audioPath,
            UseCachedCentroid: IsSpeakerAssignmentUnchanged(speaker.Id));
        var name = speaker.Name;

        rememberVoiceOperation = new CancellationTokenSource();
        var token = rememberVoiceOperation.Token;
        IsRememberingVoice = true;
        ErrorMessage = null;
        StatusMessage = $"Remembering the voice of {name}…";
        try
        {
            await voiceRememberService.RememberAsync(request, token);
            StatusMessage = $"Remembered the voice of {name}. New transcripts will name this speaker automatically.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Remembering the voice was canceled.";
        }
        catch (Exception exception)
        {
            ErrorMessage = $"The voice could not be remembered: {exception.Message}";
            StatusMessage = "The voice could not be remembered.";
            logger.LogWarning(exception, "A speaker voice could not be remembered");
        }
        finally
        {
            rememberVoiceOperation.Dispose();
            rememberVoiceOperation = null;
            IsRememberingVoice = false;
        }
    }

    /// <summary>The source track a speaker on <paramref name="source"/> was identified in, or null when there is none.</summary>
    private string? TryGetSpeakerTrackPath(TranscriptSource source)
    {
        if (recording is null)
        {
            return null;
        }

        var metadata = recording.Metadata;
        if (metadata.ImportedAudio is not null)
        {
            return source == TranscriptSource.Imported ? recording.MixPath : null;
        }

        return source == TranscriptSource.Computer ? ResolveSourcePath(recording.DirectoryPath, metadata.ComputerAudio.File) : null;
    }

    /// <summary>
    /// True when no segment moved to or from <paramref name="speakerId"/> since the transcript was generated
    /// or loaded, so a centroid kept from diarization still describes exactly this speaker's speech.
    /// </summary>
    private bool IsSpeakerAssignmentUnchanged(string speakerId) =>
        Transcript is not null
        && Transcript.Segments.All(segment =>
            string.Equals(segment.SpeakerId, speakerId, StringComparison.Ordinal)
            == string.Equals(generatedSpeakerIdsBySegmentId.GetValueOrDefault(segment.Id), speakerId, StringComparison.Ordinal));

    /// <summary>Whether "Identify speakers again" can run right now.</summary>
    public bool CanReidentifySpeakers => ReidentifyDisabledReason is null;

    /// <summary>Why "Identify speakers again" is disabled, or null when it is available.</summary>
    public string? ReidentifyDisabledReason
    {
        get
        {
            if (IsCaptureActive)
            {
                return "Not available while recording.";
            }

            if (IsBusy)
            {
                return "Wait for the current download, transcription or speaker identification to finish.";
            }

            if (IsQueueTranscribing || IsOpenRecordingInQueue)
            {
                return "Wait for the batch transcription queue to finish this recording.";
            }

            if (Transcript is null || recording is null)
            {
                return "Open a transcript first.";
            }

            if (IsShowingOriginal)
            {
                return "Switch back to the edited text first.";
            }

            if (TryGetReidentifyTrack() is null)
            {
                return "This recording has no computer or imported audio to identify speakers in. The microphone is always \"You\".";
            }

            if (!SingleSpeakerAssignment.Applies(ExpectedSpeakerCount) && !speakerModelManager.IsInstalled)
            {
                return "Download the speaker models in Settings → Models.";
            }

            return null;
        }
    }

    /// <summary>The tooltip for "Identify speakers again": what it does, or why it is disabled.</summary>
    public string ReidentifyTooltip => ReidentifyDisabledReason
        ?? "Re-run speaker identification on this transcript. The text and timings are kept; Whisper does not run again.";

    /// <summary>The audio file and source "Identify speakers again" would diarize, or null when there is none.</summary>
    private (string Path, TranscriptSource Source)? TryGetReidentifyTrack()
    {
        if (Transcript is null || recording is null)
        {
            return null;
        }

        var metadata = recording.Metadata;
        if (metadata.ImportedAudio is not null)
        {
            return Transcript.Segments.Any(segment => segment.Source == TranscriptSource.Imported)
                ? (recording.MixPath, TranscriptSource.Imported)
                : null;
        }

        var computerPath = ResolveSourcePath(recording.DirectoryPath, metadata.ComputerAudio.File);
        return computerPath is not null && Transcript.Segments.Any(segment => segment.Source == TranscriptSource.Computer)
            ? (computerPath, TranscriptSource.Computer)
            : null;
    }

    /// <summary>Some text, speaker assignment or speaker name differs from what was last loaded or saved.</summary>
    public bool HasUnsavedChanges
    {
        get
        {
            if (Transcript is null)
            {
                return false;
            }

            foreach (var segment in Transcript.Segments)
            {
                if (!savedSegments.TryGetValue(segment.Id, out var saved)
                    || !string.Equals(saved.Text, segment.Text, StringComparison.Ordinal)
                    || !string.Equals(saved.SpeakerId, segment.SpeakerId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return Transcript.Speakers.Any(speaker =>
                !savedSpeakerNames.TryGetValue(speaker.Id, out var name)
                || !string.Equals(name, speaker.Name, StringComparison.Ordinal));
        }
    }

    private void CaptureSavedState()
    {
        savedSegments = Transcript is null
            ? new(StringComparer.Ordinal)
            : Transcript.Segments.ToDictionary(segment => segment.Id, segment => (segment.Text, segment.SpeakerId), StringComparer.Ordinal);
        savedSpeakerNames = Transcript is null
            ? new(StringComparer.Ordinal)
            : Transcript.Speakers.ToDictionary(speaker => speaker.Id, speaker => speaker.Name, StringComparer.Ordinal);
    }

    private void NotifyReidentifyState()
    {
        OnPropertyChanged(nameof(CanReidentifySpeakers));
        OnPropertyChanged(nameof(ReidentifyDisabledReason));
        OnPropertyChanged(nameof(ReidentifyTooltip));
        ReidentifySpeakersCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Re-runs speaker identification on the existing transcript's computer (or imported) track: no
    /// Whisper, and no change to any text or timing. Unsaved edits are saved first. Cancelling, or a
    /// failure, leaves the stored transcript untouched.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanReidentifySpeakers))]
    private async Task ReidentifySpeakersAsync()
    {
        if (!CanReidentifySpeakers || Transcript is null || recording is null || TryGetReidentifyTrack() is not { } track)
        {
            return;
        }

        var recordingId = recording.Metadata.Id;
        var recordingDirectory = recording.DirectoryPath;

        if (HasUnsavedChanges)
        {
            await SaveTranscriptAsync();
            if (HasUnsavedChanges)
            {
                StatusMessage = "Your edits could not be saved, so speaker identification was not started.";
                return;
            }
        }

        var input = Transcript;
        reidentifyOperation = new CancellationTokenSource();
        var token = reidentifyOperation.Token;
        IsReidentifying = true;
        IsProgressIndeterminate = true;
        ProgressValue = 0;
        ErrorMessage = null;
        RunNote = null;
        StatusMessage = "Identifying speakers…";
        NotifyDerivedProperties();

        try
        {
            var request = new SpeakerReidentificationRequest(
                input,
                recordingDirectory,
                track.Path,
                track.Source,
                ExpectedSpeakerCount,
                SpeakerMatchThreshold,
                ThreadCount);
            var progress = new Progress<double>(fraction =>
            {
                IsProgressIndeterminate = false;
                ProgressValue = fraction;
                StatusMessage = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Identifying speakers · {fraction:P0}");
            });

            var updated = await speakerReidentifier.ReidentifyAsync(request, progress, token);
            await transcriptRepository.SaveAsync(recordingDirectory, updated, token);

            if (recording?.Metadata.Id == recordingId)
            {
                Transcript = updated;
                var found = updated.Segments
                    .Where(segment => segment.Source == track.Source)
                    .Select(segment => segment.SpeakerId)
                    .Distinct()
                    .Count();
                StatusMessage = $"Speakers identified: {found} found. Text and timings are unchanged.";
                RunNote = StatusMessage;
                TranscriptSaved?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            if (recording?.Metadata.Id == recordingId)
            {
                StatusMessage = "Speaker identification canceled. The transcript was not changed.";
                RunNote = StatusMessage;
            }
        }
        catch (Exception exception)
        {
            if (recording?.Metadata.Id == recordingId)
            {
                ErrorMessage = $"Speaker identification failed: {exception.Message}";
                StatusMessage = "Speaker identification failed. The transcript was not changed.";
            }

            logger.LogError(exception, "Speaker identification failed for recording {RecordingId}", recordingId);
        }
        finally
        {
            reidentifyOperation.Dispose();
            reidentifyOperation = null;
            IsReidentifying = false;
            IsProgressIndeterminate = false;
            NotifyDerivedProperties();
        }
    }

    /// <summary>The toolbar's "Speakers" segment: group the transcript into paragraphs by speaker.</summary>
    [RelayCommand]
    private void ShowSpeakersView() => IsSpeakerView = true;

    /// <summary>The toolbar's "Segments" segment: one row per Whisper segment.</summary>
    [RelayCommand]
    private void ShowSegmentsView() => IsSpeakerView = false;

    /// <summary>Switches the reading view between the edited and the original text.</summary>
    [RelayCommand]
    private void ToggleShowOriginal()
    {
        if (!HasEdits && !IsShowingOriginal)
        {
            return;
        }

        IsShowingOriginal = !IsShowingOriginal;
    }

    /// <summary>Enter or F2 on the selected row: opens its editor (Speakers view: the selected paragraph; Segments view: the selected segment).</summary>
    [RelayCommand]
    private void BeginEditSelected()
    {
        if (IsShowingOriginal)
        {
            return;
        }

        if (IsSpeakerView)
        {
            SelectedTurn?.BeginEditCommand.Execute(null);
        }
        else
        {
            SelectedTranscriptSegment?.BeginEditCommand.Execute(null);
        }
    }

    [RelayCommand]
    private void SeekTurn(SpeakerTurnViewModel? turn)
    {
        if (turn is null)
        {
            return;
        }

        playbackService.Seek(turn.Start);
        playbackEngaged = true;
        IsFollowingPlayback = true;
        HighlightAt(turn.Start);
    }

    [RelayCommand]
    private void IncreaseFontSize() => TranscriptFontSize += 1;

    [RelayCommand]
    private void DecreaseFontSize() => TranscriptFontSize -= 1;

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
        var target = recording;
        var recordingId = target.Metadata.Id;

        transcriptionOperation = new CancellationTokenSource();
        IsTranscribing = true;
        IsProgressIndeterminate = true;
        ProgressValue = 0;
        ErrorMessage = null;
        RunNote = null;
        StatusMessage = "Preparing transcription…";
        NotifyDerivedProperties();

        try
        {
            var options = new TranscriptionJobOptions(
                SelectedModel.Model,
                SelectedLanguage,
                GpuDeviceIndex,
                ThreadCount,
                UseFlashAttention,
                IdentifySpeakers,
                ExpectedSpeakerCount,
                SpeakerMatchThreshold);
            var progress = new Progress<TranscriptionProgress>(value =>
            {
                IsProgressIndeterminate = value.Fraction is null;
                ProgressValue = value.Fraction ?? 0;
                StatusMessage = $"Track {value.TrackNumber} of {value.TrackCount} · {value.Source} · {value.Message}";
                lastProgressWasSpeakerIdentification = value.Message.Contains("Identifying speakers", StringComparison.Ordinal);
            });

            var result = await runner.RunAsync(target, options, progress, transcriptionOperation.Token);
            var generated = result.Transcript;
            var speakerModelsMissing = result.SpeakerModelsMissing;
            var speechModelMissing = result.SpeechModelMissing;

            // The user may have switched to a different recording while this awaited; only reflect the
            // result in the UI if the recording this transcription was for is still the one loaded. The
            // transcript is already correctly saved to `recordingDirectory` above regardless.
            if (recording?.Metadata.Id == recordingId)
            {
                Transcript = generated;
                StatusMessage = generated.Status == TranscriptStatus.Complete
                    ? "Transcription complete"
                    : "Transcription completed partially. See the reported source error.";
                if (speakerModelsMissing)
                {
                    StatusMessage += " · speaker identification skipped: speaker models are not installed.";
                }
                else if (IdentifySpeakers && ExpectedSpeakerCount > 0)
                {
                    var found = CountDiarizedSpeakers(generated);
                    if (found > 0 && found < ExpectedSpeakerCount)
                    {
                        StatusMessage += $" · Only {found} of {ExpectedSpeakerCount} expected speakers could be told apart.";
                    }
                }

                if (speechModelMissing)
                {
                    StatusMessage += " · silence skipping unavailable: silence detection model is not installed.";
                }

                ErrorMessage = generated.Errors.Count == 0 ? null : string.Join(Environment.NewLine, generated.Errors);
                RunNote = string.Equals(StatusMessage, "Transcription complete", StringComparison.Ordinal) ? null : StatusMessage;

                if (generated.Segments.Count > 0)
                {
                    TranscriptionCompleted?.Invoke(this, EventArgs.Empty);
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (recording?.Metadata.Id == recordingId)
            {
                StatusMessage = lastProgressWasSpeakerIdentification
                    ? "Transcription canceled. Speaker identification is finishing its current chunk in the background; its result is discarded."
                    : "Transcription canceled. The existing transcript was preserved.";
                RunNote = StatusMessage;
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
            lastProgressWasSpeakerIdentification = false;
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
        reidentifyOperation?.Cancel();
        rememberVoiceOperation?.Cancel();
    }

    [RelayCommand]
    private void SeekSegment(TranscriptSegmentViewModel? segment)
    {
        if (segment is null)
        {
            return;
        }

        playbackService.Seek(segment.Segment.Start);
        playbackEngaged = true;
        IsFollowingPlayback = true;
        HighlightAt(segment.Segment.Start);
        SelectedTranscriptSegment = segment;
    }

    /// <summary>The "Back to playing" button: resume following and scroll the playing row into view now.</summary>
    [RelayCommand]
    private void ResumeFollowing()
    {
        IsFollowingPlayback = true;
        ScrollToPlayingRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Called by the view when the user scrolls the transcript by hand; the highlight keeps moving but the view stops following it.</summary>
    public void PauseFollowing() => IsFollowingPlayback = false;

    /// <summary>
    /// Moves the playing-row highlight to the segment (and paragraph) that contains
    /// <paramref name="position"/>: the last segment that starts at or before it, so a gap keeps the
    /// previous segment until the next one starts. Called on every UI tick, so it does a binary search
    /// and touches properties only when the playing row actually changes. While playback is idle the
    /// highlight moves only when the position itself changes (a scrub), so a Stop, which resets the
    /// position to zero, is announced with <see cref="NotifyPlaybackStopped"/> and leaves it where it was.
    /// </summary>
    public void UpdatePlaybackPosition(TimeSpan position, bool isPlaying)
    {
        var activeChanged = isPlaying != isPlaybackActive;
        var moved = position != lastPlaybackPosition;
        isPlaybackActive = isPlaying;
        lastPlaybackPosition = position;
        playbackEngaged |= isPlaying;

        if (playbackEngaged && (isPlaying || moved))
        {
            SetPlayingSegment(FindSegmentAt(position));
        }

        if (activeChanged)
        {
            OnPropertyChanged(nameof(IsPlaybackActive));
            OnPropertyChanged(nameof(IsBackToPlayingVisible));
        }
    }

    /// <summary>A timestamp was clicked: highlight its row at once instead of waiting for the next tick, even when playback is idle.</summary>
    private void HighlightAt(TimeSpan position)
    {
        lastPlaybackPosition = position;
        SetPlayingSegment(FindSegmentAt(position));
    }

    /// <summary>Playback was stopped: it is no longer playing, and the reset position must not move the highlight.</summary>
    public void NotifyPlaybackStopped()
    {
        lastPlaybackPosition = TimeSpan.Zero;
        if (isPlaybackActive)
        {
            isPlaybackActive = false;
            OnPropertyChanged(nameof(IsPlaybackActive));
            OnPropertyChanged(nameof(IsBackToPlayingVisible));
        }
    }

    private TranscriptSegmentViewModel? FindSegmentAt(TimeSpan position)
    {
        // Upper bound: the first segment starting after the position; the answer is the one before it.
        int low = 0, high = segmentsByStart.Length;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (segmentsByStart[middle].Segment.Start <= position)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low == 0 ? null : segmentsByStart[low - 1];
    }

    private void SetPlayingSegment(TranscriptSegmentViewModel? segment)
    {
        if (ReferenceEquals(segment, PlayingSegment))
        {
            return;
        }

        if (PlayingSegment is { } previous)
        {
            previous.IsPlaying = false;
        }

        PlayingSegment = segment;
        if (segment is not null)
        {
            segment.IsPlaying = true;
        }

        var turn = segment is not null && turnBySegmentId.TryGetValue(segment.Id, out var found) ? found : null;
        SetPlayingTurn(turn);
        OnPropertyChanged(nameof(PlayingSegment));
        OnPropertyChanged(nameof(IsBackToPlayingVisible));
        PlayingRowChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetPlayingTurn(SpeakerTurnViewModel? turn)
    {
        if (ReferenceEquals(turn, PlayingTurn))
        {
            return;
        }

        if (PlayingTurn is { } previous)
        {
            previous.IsPlaying = false;
        }

        PlayingTurn = turn;
        if (turn is not null)
        {
            turn.IsPlaying = true;
        }

        OnPropertyChanged(nameof(PlayingTurn));
    }

    partial void OnIsFollowingPlaybackChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(IsBackToPlayingVisible));
    }

    /// <summary>
    /// Replaces the current search match (the one Prev/Next is sitting on), then moves to the next
    /// match from the same place rather than jumping back to the top of the transcript.
    /// </summary>
    [RelayCommand]
    private void ReplaceCurrentMatch()
    {
        var query = SearchText.Trim();
        if (query.Length == 0 || IsShowingOriginal)
        {
            return;
        }

        var target = Segments.FirstOrDefault(segment => segment.IsCurrentMatch && segment.IsMatch)
            ?? Segments.FirstOrDefault(segment => segment.IsMatch);
        if (target is null)
        {
            return;
        }

        var resumeIndex = Segments.IndexOf(target);
        var updated = TranscriptTextEditing.ReplaceFirst(target.Text, query, ReplaceText, out var replaced);
        if (!replaced)
        {
            return;
        }

        target.Text = updated;
        RebuildTurns();
        ApplySearch();
        SelectMatchFrom(resumeIndex);
        StatusMessage = "Replaced 1 match. Choose Save edits to keep it.";
    }

    /// <summary>Replaces every match of the search text across all segments.</summary>
    [RelayCommand]
    private void ReplaceAllMatches()
    {
        var query = SearchText.Trim();
        if (query.Length == 0 || IsShowingOriginal)
        {
            return;
        }

        var total = 0;
        foreach (var segment in Segments)
        {
            var updated = TranscriptTextEditing.Replace(segment.Text, query, ReplaceText, out var count);
            if (count == 0)
            {
                continue;
            }

            segment.Text = updated;
            total += count;
        }

        if (total == 0)
        {
            StatusMessage = "No matches to replace.";
            return;
        }

        RebuildTurns();
        ApplySearch();
        StatusMessage = $"Replaced {total} match{(total == 1 ? string.Empty : "es")}. Choose Save edits to keep them.";
    }

    [RelayCommand]
    private async Task SaveTranscriptAsync()
    {
        if (Transcript is null || recording is null || IsShowingOriginal)
        {
            return;
        }

        try
        {
            var speakerAssignmentsChanged = Segments.Any(segment =>
                !string.Equals(
                    segment.SpeakerId,
                    generatedSpeakerIdsBySegmentId.GetValueOrDefault(segment.Id),
                    StringComparison.Ordinal));
            var speakerNamesChanged = Speakers.Any(speaker =>
                !string.Equals(
                    speaker.Name,
                    generatedSpeakerNamesById.GetValueOrDefault(speaker.Id),
                    StringComparison.Ordinal));
            Transcript.Edited = Segments.Any(segment => segment.HasEdit) || speakerAssignmentsChanged || speakerNamesChanged;
            await transcriptRepository.SaveAsync(recording.DirectoryPath, Transcript);
            CaptureSavedState();
            TranscriptSaved?.Invoke(this, EventArgs.Empty);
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
                destination,
                markers: recording.Metadata.Markers.ToArray());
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
        reidentifyOperation?.Cancel();
        rememberVoiceOperation?.Cancel();
        GC.SuppressFinalize(this);
    }

    partial void OnSelectedModelChanged(ModelOptionViewModel? value)
    {
        if (value is not null && !applyingFallback)
        {
            defaultModel = value.Model;
        }

        OnPropertyChanged(nameof(CardModel));
        MarkDefaultModel();
        NotifyDerivedProperties();
    }

    partial void OnTranscriptChanged(Transcript? value)
    {
        // A different transcript always opens on its edited text.
        IsShowingOriginal = false;
        Segments.Clear();
        Speakers.Clear();
        generatedSpeakerIdsBySegmentId.Clear();
        generatedSpeakerNamesById.Clear();

        // The playing-row view models are about to be discarded; drop them quietly (their IsPlaying is
        // irrelevant once they leave the lists) and re-resolve against the new instances below.
        PlayingSegment = null;
        PlayingTurn = null;
        playbackEngaged = isPlaybackActive;

        if (value is not null)
        {
            foreach (var speaker in value.Speakers)
            {
                var speakerViewModel = new SpeakerViewModel(speaker) { ColorIndex = Speakers.Count };
                speakerViewModel.NameChanged += OnSpeakerNameChanged;
                Speakers.Add(speakerViewModel);
                generatedSpeakerNamesById[speaker.Id] = speaker.Name;
            }

            foreach (var segment in value.Segments)
            {
                var segmentViewModel = new TranscriptSegmentViewModel(segment, ResolveSpeakerName, Speakers, ResolveSpeakerColorIndex);
                segmentViewModel.SpeakerChanged += OnSegmentSpeakerChanged;
                segmentViewModel.PropertyChanged += OnSegmentPropertyChanged;
                Segments.Add(segmentViewModel);
                generatedSpeakerIdsBySegmentId[segment.Id] = segment.SpeakerId;
            }
        }

        CaptureSavedState();
        segmentsByStart = [.. Segments.OrderBy(segment => segment.Segment.Start)];
        RebuildTurns();
        ApplySearch();
        OnPropertyChanged(nameof(HasTranscript));
        OnPropertyChanged(nameof(HasSegments));
        OnPropertyChanged(nameof(IsTranscriptEmpty));
        OnPropertyChanged(nameof(TranscriptSummary));
        NotifyEditStateProperties();
        NotifyCardProperties();
        RememberVoiceCommand.NotifyCanExecuteChanged();
    }

    /// <summary>A segment's <c>HasEdit</c> moved, so whether the transcript has any edits (the view-original chip) may have too.</summary>
    private void OnSegmentPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        _ = sender;
        if (e.PropertyName == nameof(TranscriptSegmentViewModel.HasEdit))
        {
            NotifyEditStateProperties();
        }
    }

    private void NotifyEditStateProperties()
    {
        OnPropertyChanged(nameof(HasEdits));
        OnPropertyChanged(nameof(ShowViewOriginalChip));
        OnPropertyChanged(nameof(ViewOriginalChipText));
        OnPropertyChanged(nameof(CanEditTranscript));
        OnPropertyChanged(nameof(CanReplace));
        NotifyReidentifyState();
    }

    partial void OnIsShowingOriginalChanged(bool value)
    {
        foreach (var segment in Segments)
        {
            segment.SetShowingOriginal(value);
        }

        foreach (var turn in Turns)
        {
            turn.SetShowingOriginal(value);
        }

        NotifyEditStateProperties();
    }

    partial void OnTranscriptFontSizeChanged(double value)
    {
        var clamped = Math.Clamp(value, 12, 24);
        if (clamped != value)
        {
            TranscriptFontSize = clamped;
            return;
        }

        OnPropertyChanged(nameof(FontSizeLabel));
    }

    partial void OnSelectedTranscriptSegmentChanged(TranscriptSegmentViewModel? value) =>
        SelectedTurn = value is null
            ? null
            : Turns.FirstOrDefault(turn => turn.Turn.Segments.Any(segment => ReferenceEquals(segment, value.Segment) || segment.Id == value.Segment.Id));

    partial void OnSearchTextChanged(string value)
    {
        _ = value;
        OnPropertyChanged(nameof(SearchQuery));
        ApplySearch();
    }

    partial void OnIsSpeakerViewChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(IsSegmentsView));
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
        OnPropertyChanged(nameof(IsDownloadingSpeakerModels));
        OnPropertyChanged(nameof(IsDownloadingSpeechModel));
        SyncDownloadRows();
    }

    partial void OnIsReidentifyingChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(IsBusy));
        NotifyReidentifyState();
    }

    partial void OnIsRememberingVoiceChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(IsBusy));
        NotifyReidentifyState();
        RememberVoiceCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsCaptureActiveChanged(bool value)
    {
        _ = value;
        NotifyReidentifyState();
        RememberVoiceCommand.NotifyCanExecuteChanged();
    }

    partial void OnSpeakerMatchThresholdChanged(double value)
    {
        var clamped = Math.Clamp(value, 0.3, 0.9);
        if (clamped != value)
        {
            SpeakerMatchThreshold = clamped;
            return;
        }

        OnPropertyChanged(nameof(MatchSensitivityLabel));
    }

    public void RefreshModelsForSettings() =>
        RefreshModels(defaultModel ?? SelectedModel?.Model ?? TranscriptionModel.SmallEn);

    private void RefreshModels(TranscriptionModel preferred)
    {
        var recommended = modelManager.GetRecommendedModel(accelerationManager.Probe().SelectedBackend);
        Models.Clear();
        foreach (var descriptor in modelManager.GetModels())
        {
            Models.Add(new ModelOptionViewModel(descriptor, descriptor.Model == recommended, Cancel));
        }

        InstalledModels.Clear();
        foreach (var model in Models.Where(item => item.IsInstalled))
        {
            InstalledModels.Add(model);
        }

        OnPropertyChanged(nameof(HasInstalledModels));
        OnPropertyChanged(nameof(HasNoInstalledModels));

        SelectedModel = Models.FirstOrDefault(item => item.Model == preferred) ?? Models.FirstOrDefault();
        OnPropertyChanged(nameof(CardModel));

        // The rows are new objects: carry the default mark and any download still running onto them.
        MarkDefaultModel();
        SyncDownloadRows();
    }

    /// <summary>Puts the "Default" chip on the selected model's row only.</summary>
    private void MarkDefaultModel()
    {
        foreach (var row in Models)
        {
            row.IsDefault = ReferenceEquals(row, SelectedModel);
        }
    }

    /// <summary>
    /// Mirrors the running download onto the row it belongs to (and clears every other row), so Settings →
    /// Models can draw per-row progress and Cancel. Safe to call at any time; does nothing when idle.
    /// </summary>
    private void SyncDownloadRows()
    {
        foreach (var row in Models)
        {
            if (downloadingModel is { } model && row.Model == model && IsDownloading)
            {
                row.SetDownloadState(true, IsProgressIndeterminate ? 0 : ProgressValue);
            }
            else if (row.IsDownloading)
            {
                row.SetDownloadState(false, 0);
            }
        }
    }

    /// <summary>Which download the shared <see cref="IsDownloading"/> flag currently stands for.</summary>
    private enum DownloadTarget
    {
        None,
        WhisperModel,
        SpeakerModels,
        SpeechModel,
    }

    /// <summary>The speaker-identification models are downloading (Settings → Models row).</summary>
    public bool IsDownloadingSpeakerModels => IsDownloading && activeDownload == DownloadTarget.SpeakerModels;

    /// <summary>The silence-detection model is downloading (Settings → Models row).</summary>
    public bool IsDownloadingSpeechModel => IsDownloading && activeDownload == DownloadTarget.SpeechModel;

    public string SpeakerModelsSizeLabel => FormatBytes(speakerModelManager.ApproximateSizeBytes);

    public string SpeechModelSizeLabel => FormatBytes(speechModelManager.ApproximateSizeBytes);

    private void BeginDownload(DownloadTarget target, TranscriptionModel? model = null)
    {
        activeDownload = target;
        downloadingModel = model;
        IsDownloading = true;
    }

    private void EndDownload()
    {
        IsDownloading = false;
        IsProgressIndeterminate = false;
        activeDownload = DownloadTarget.None;
        downloadingModel = null;
        SyncDownloadRows();
        OnPropertyChanged(nameof(IsDownloadingSpeakerModels));
        OnPropertyChanged(nameof(IsDownloadingSpeechModel));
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
        OnPropertyChanged(nameof(CanReplace));
        OnPropertyChanged(nameof(AreSpeakerModelsInstalled));
        OnPropertyChanged(nameof(SpeakerModelsStateLabel));
        OnPropertyChanged(nameof(CanDownloadSpeakerModels));
        OnPropertyChanged(nameof(CanRemoveSpeakerModels));
        OnPropertyChanged(nameof(IsSpeechModelInstalled));
        OnPropertyChanged(nameof(SpeechModelStateLabel));
        OnPropertyChanged(nameof(CanDownloadSpeechModel));
        OnPropertyChanged(nameof(CanRemoveSpeechModel));
        OnPropertyChanged(nameof(GatingStatusText));
        NotifyReidentifyState();
        NotifyCardProperties();
    }

    /// <summary>Raises every property the Local transcription card derives from the model, transcript and run state.</summary>
    private void NotifyCardProperties()
    {
        OnPropertyChanged(nameof(StatusChip));
        OnPropertyChanged(nameof(StatusChipText));
        OnPropertyChanged(nameof(StatusChipKind));
        OnPropertyChanged(nameof(IsOpenRecordingInQueue));
        OnPropertyChanged(nameof(IsOpenRecordingQueueRunning));
        OnPropertyChanged(nameof(IsQueueProgressIndeterminate));
        OnPropertyChanged(nameof(QueueStatusMessage));
        OnPropertyChanged(nameof(IsSelectedModelMissing));
        OnPropertyChanged(nameof(ShowPrimaryDownload));
        OnPropertyChanged(nameof(ShowSecondaryDownload));
        OnPropertyChanged(nameof(ShowTranscribeAction));
        OnPropertyChanged(nameof(ShowRetranscribeAction));
        OnPropertyChanged(nameof(ShowOpenTranscriptAction));
        OnPropertyChanged(nameof(IsSpeakerCountAuto));
        OnPropertyChanged(nameof(CanAdjustMatchSensitivity));
        OnPropertyChanged(nameof(MissingModelsNote));
        OnPropertyChanged(nameof(HasMissingModelsNote));
    }

    partial void OnProgressValueChanged(double value)
    {
        _ = value;
        OnPropertyChanged(nameof(StatusChip));
        OnPropertyChanged(nameof(StatusChipText));
        SyncDownloadRows();
    }

    partial void OnIsProgressIndeterminateChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(StatusChip));
        OnPropertyChanged(nameof(StatusChipText));
        SyncDownloadRows();
    }

    partial void OnIdentifySpeakersChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(CanAdjustMatchSensitivity));
        OnPropertyChanged(nameof(MissingModelsNote));
        OnPropertyChanged(nameof(HasMissingModelsNote));
    }

    partial void OnExpectedSpeakerCountChanged(int value)
    {
        _ = value;
        NotifyReidentifyState();
        OnPropertyChanged(nameof(IsSpeakerCountAuto));
        OnPropertyChanged(nameof(CanAdjustMatchSensitivity));
        OnPropertyChanged(nameof(MissingModelsNote));
        OnPropertyChanged(nameof(HasMissingModelsNote));
    }

    private Action<ModelDownloadProgress> CreateDownloadProgressHandler(string displayName) => value =>
    {
        IsProgressIndeterminate = value.Fraction is null;
        ProgressValue = value.Fraction ?? 0;
        StatusMessage = value.TotalBytes is > 0
            ? $"Downloading {displayName} · {value.Fraction:P0}"
            : $"Downloading {displayName} · {FormatBytes(value.BytesReceived)}";
    };

    private string ResolveSpeakerName(string? speakerId) =>
        Transcript is null ? "Unknown" : TranscriptSpeakers.ResolveSpeakerName(Transcript, speakerId);

    private int ResolveSpeakerColorIndex(string? speakerId) =>
        Speakers.FirstOrDefault(speaker => string.Equals(speaker.Id, speakerId, StringComparison.Ordinal))?.ColorIndex ?? 0;

    private void RebuildTurns()
    {
        Turns.Clear();
        turnBySegmentId.Clear();
        if (Transcript is null)
        {
            SelectedTurn = null;
            ResolvePlayingRowAfterRebuild();
            return;
        }

        foreach (var turn in TranscriptSpeakers.GroupIntoTurns(Transcript))
        {
            var turnViewModel = new SpeakerTurnViewModel(turn, ResolveSpeakerName, ResolveSpeakerColorIndex);
            turnViewModel.TextEdited += OnTurnTextEdited;
            turnViewModel.SetShowingOriginal(IsShowingOriginal);
            Turns.Add(turnViewModel);
            foreach (var segment in turn.Segments)
            {
                turnBySegmentId[segment.Id] = turnViewModel;
            }
        }

        ResolvePlayingRowAfterRebuild();

        // Turn objects are recreated above, so a turn highlighted for the current search/seek
        // selection must be re-resolved against the new instances (e.g. after a speaker reassignment)
        // rather than left pointing at a now-discarded turn.
        var selectedSegment = SelectedTranscriptSegment;
        SelectedTurn = selectedSegment is null
            ? null
            : Turns.FirstOrDefault(candidate => candidate.Turn.Segments.Any(segment => ReferenceEquals(segment, selectedSegment.Segment) || segment.Id == selectedSegment.Segment.Id));
    }

    /// <summary>
    /// Turn view models were just recreated (or the whole transcript was replaced), so the playing
    /// turn must be re-resolved against the new instances, the same way <see cref="SelectedTurn"/> is.
    /// The playing segment is re-resolved too when the transcript itself changed. Rebuilding the
    /// <see cref="Turns"/> collection resets the list's scroll, so the view is told to follow again.
    /// </summary>
    private void ResolvePlayingRowAfterRebuild()
    {
        PlayingTurn = null;
        if (Transcript is null)
        {
            PlayingSegment = null;
            OnPropertyChanged(nameof(PlayingTurn));
            OnPropertyChanged(nameof(PlayingSegment));
            OnPropertyChanged(nameof(IsBackToPlayingVisible));
            return;
        }

        // After a transcript replacement the old PlayingSegment instance was dropped; otherwise it is
        // still one of the live segments.
        var segment = playbackEngaged ? PlayingSegment ?? FindSegmentAt(lastPlaybackPosition) : null;
        PlayingSegment = null;
        SetPlayingSegment(segment);
        OnPropertyChanged(nameof(PlayingTurn));
        OnPropertyChanged(nameof(PlayingSegment));
        OnPropertyChanged(nameof(IsBackToPlayingVisible));
    }

    private void OnSpeakerNameChanged(object? sender, EventArgs e)
    {
        RememberVoiceCommand.NotifyCanExecuteChanged();
        var speakerId = (sender as SpeakerViewModel)?.Id;
        if (speakerId is null)
        {
            foreach (var segment in Segments)
            {
                segment.RefreshSpeakerName();
            }

            foreach (var turn in Turns)
            {
                turn.RefreshSpeakerName();
            }

            return;
        }

        foreach (var segment in Segments.Where(segment => string.Equals(segment.SpeakerId, speakerId, StringComparison.Ordinal)))
        {
            segment.RefreshSpeakerName();
        }

        foreach (var turn in Turns.Where(turn => string.Equals(turn.SpeakerId, speakerId, StringComparison.Ordinal)))
        {
            turn.RefreshSpeakerName();
        }
    }

    /// <summary>
    /// Writes a reading-view paragraph edit back over the segments that produced the paragraph, so
    /// per-segment timing, speaker attribution, and <c>OriginalText</c> all survive the edit, then
    /// refreshes the segment rows and the turn grouping from the updated transcript.
    /// </summary>
    private void OnTurnTextEdited(object? sender, EventArgs e)
    {
        if (sender is not SpeakerTurnViewModel turn || isApplyingTurnEdit)
        {
            return;
        }

        isApplyingTurnEdit = true;
        try
        {
            if (!TranscriptTextEditing.ApplyTurnEdit(turn.Turn.Segments, turn.Text))
            {
                return;
            }

            foreach (var segment in Segments)
            {
                segment.RefreshTextFromModel();
            }

            RebuildTurns();
            ApplySearch();
            StatusMessage = "Transcript edited. Choose Save edits to keep it.";
        }
        finally
        {
            isApplyingTurnEdit = false;
        }
    }

    /// <summary>Makes the first match at or after <paramref name="index"/> the current one, wrapping to the first match.</summary>
    private void SelectMatchFrom(int index)
    {
        var next = Segments.Skip(Math.Max(index, 0)).FirstOrDefault(segment => segment.IsMatch)
            ?? Segments.FirstOrDefault(segment => segment.IsMatch);
        if (next is null)
        {
            return;
        }

        foreach (var segment in Segments)
        {
            segment.IsCurrentMatch = false;
        }

        next.IsCurrentMatch = true;
        SelectedTranscriptSegment = next;
        RefreshSearchPresentation();
    }

    /// <summary>
    /// Brings the find row's counter ("2 of 4") and each paragraph's current-match index in step with the
    /// segments' <c>IsMatch</c>/<c>IsCurrentMatch</c> flags. The paragraph holding the current match
    /// strengthens that one match; every other match in the transcript takes the lighter colour.
    /// </summary>
    private void RefreshSearchPresentation()
    {
        var query = SearchText.Trim();
        var matches = Segments.Where(segment => segment.IsMatch).ToList();
        var current = matches.FindIndex(segment => segment.IsCurrentMatch);
        SearchCounter = query.Length == 0
            ? string.Empty
            : matches.Count == 0
                ? "No matches"
                : current < 0
                    ? $"{matches.Count} match{(matches.Count == 1 ? string.Empty : "es")}"
                    : $"{current + 1} of {matches.Count}";

        foreach (var turn in Turns)
        {
            turn.HighlightIndex = TranscriptSegmentViewModel.NoCurrentMatch;
        }

        if (current >= 0 && turnBySegmentId.TryGetValue(matches[current].Id, out var holder))
        {
            var before = 0;
            foreach (var segment in holder.Turn.Segments)
            {
                if (string.Equals(segment.Id, matches[current].Id, StringComparison.Ordinal))
                {
                    break;
                }

                before += HighlightSplitter.Split(segment.Text, query).Count(span => span.IsMatch);
            }

            holder.HighlightIndex = before;
        }
    }

    private void OnSegmentSpeakerChanged(object? sender, EventArgs e)
    {
        if (suppressSpeakerRebuild)
        {
            return;
        }

        RebuildTurns();
        ApplySearch();
    }

    private void ApplySearch()
    {
        var query = SearchText.Trim();
        foreach (var segment in Segments)
        {
            // OrdinalIgnoreCase matches the library-wide TranscriptSearch index and
            // TranscriptTextEditing.Replace, so highlighting, Prev/Next, and replace always agree.
            segment.IsMatch = query.Length > 0 && segment.Text.Contains(query, StringComparison.OrdinalIgnoreCase);
            segment.IsCurrentMatch = false;
        }

        foreach (var turn in Turns)
        {
            turn.IsMatch = query.Length > 0 && turn.Text.Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        var first = Segments.FirstOrDefault(segment => segment.IsMatch);
        if (first is not null)
        {
            first.IsCurrentMatch = true;
            SelectedTranscriptSegment = first;
        }
        else if (query.Length == 0)
        {
            // Clearing the search box (as opposed to searching for something with no matches) should
            // also drop the reading view's highlighted turn/segment rather than leave a stale match
            // selected with no search text to justify it.
            SelectedTranscriptSegment = null;
        }

        var count = Segments.Count(segment => segment.IsMatch);
        SearchStatus = query.Length == 0 ? string.Empty : $"{count} match{(count == 1 ? string.Empty : "es")}";
        OnPropertyChanged(nameof(HasSearchResults));
        OnPropertyChanged(nameof(CanReplace));
        RefreshSearchPresentation();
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
        RefreshSearchPresentation();
    }

    private static string? ResolveSourcePath(string directory, string? fileName) =>
        string.IsNullOrWhiteSpace(fileName) ? null : Path.Combine(directory, fileName);

    /// <summary>
    /// Counts the distinct speakers the diarizer actually assigned on the diarized track (Computer or
    /// Imported; the microphone track is always the single known speaker <c>You</c> and is excluded).
    /// Used to tell the user honestly when fewer speakers were told apart than requested; a speaker
    /// counts only when it holds a real share of the speech (<see cref="SpeakerSubstance"/>), the
    /// same rule the diarizer's own warning uses.
    /// </summary>
    private static int CountDiarizedSpeakers(Transcript transcript) =>
        SpeakerSubstance.CountSubstantive(
            transcript.Segments
                .Where(segment => segment.Source != TranscriptSource.You && segment.SpeakerId is not null)
                .GroupBy(segment => segment.SpeakerId, StringComparer.Ordinal)
                .Select(group => group.Sum(segment => Math.Max(0d, (segment.End - segment.Start).TotalSeconds)))
                .ToList());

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

public sealed record SpeakerCountOption(int Count, string DisplayName);
