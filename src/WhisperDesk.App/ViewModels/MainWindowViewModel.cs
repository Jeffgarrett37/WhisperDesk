using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WhisperDesk.App.Services;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Audio.Compression;
using WhisperDesk.Audio.Devices;
using WhisperDesk.Audio.Import;
using WhisperDesk.Audio.Models;
using WhisperDesk.Audio.Monitoring;
using WhisperDesk.Audio.Playback;
using WhisperDesk.Audio.Recovery;
using WhisperDesk.Audio.Waveform;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Settings;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Search;
using WhisperDesk.Transcription.Speakers;
using WhisperDesk.Update;

namespace WhisperDesk.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject, IDisposable, ICompressionHost
{
    private readonly IAudioDeviceService deviceService;
    private readonly IProcessApplicationService processService;
    private readonly IRecordingService recordingService;
    private readonly IWindowAlertService? windowAlertService;
    private readonly IAppLifetime appLifetime;
    private readonly IGlobalHotkeyService? hotkeyService;
    private readonly IRecordingCompressionScheduler? compressionScheduler;
    private readonly Dispatcher compressionDispatcher;
    private readonly IRecordingRecoveryService recoveryService;
    private readonly IPlaybackService playbackService;
    private readonly ISettingsStore settingsStore;
    private readonly IRecordingStorage recordingStorage;
    private readonly IRecordingImportService importService;
    private readonly IDesktopDialogService dialogService;
    private readonly IClipboardService clipboardService;
    private readonly ITranscriptRepository transcriptRepository;
    private readonly IAccelerationManager accelerationManager;
    private readonly IAccelerationPackManager accelerationPackManager;
    private readonly IUpdateCredentialStore updateCredentialStore;
    private readonly IUpdateService updateService;
    private readonly ITranscriptSearchIndex searchIndex;
    private readonly AppVersionInfo appVersionInfo;
    private readonly ILogger<MainWindowViewModel> logger;
    private readonly IThemeService? themeService;
    private readonly IInputLevelMonitor? inputMonitor;
    private readonly IWaveformService? waveformService;
    private CancellationTokenSource? waveformOperation;

    // The idle meters' target as last handed to the monitor (so an unchanged target is not re-sent), and
    // whether a recording is about to open captures (the monitor must stay stopped until it has).
    private InputMonitorTarget? appliedMonitorTarget;
    private bool monitorSuspended;

    // The "Test Mic" toggle: the microphone meter runs only while it is on, and it ends itself after
    // MicTestDuration. The clock is injectable so tests can move time without waiting.
    private readonly TimeProvider timeProvider;
    private long micTestStartedAt;

    // True while a device refresh reassigns the selections, so its programmatic changes are not mistaken
    // for the user picking a device (which dismisses the selection notice).
    private bool refreshingDevices;

    /// <summary>How long the "Test Mic" toggle keeps the microphone open before it switches itself off.</summary>
    public static readonly TimeSpan MicTestDuration = TimeSpan.FromSeconds(30);
    private readonly LevelHistoryBuffer microphoneHistory = new();
    private readonly LevelHistoryBuffer computerHistory = new();
    private readonly LevelSampler microphoneSampler = new();
    private readonly LevelSampler computerSampler = new();
    private string? transcribingRecordingId;
    private CancellationTokenSource? cudaPackOperation;
    private CancellationTokenSource? updateOperation;
    private CancellationTokenSource? librarySearchOperation;
    private Task? searchIndexRefresh;
    private string? pendingUpdateToken;
    private UpdateRelease? availableUpdate;
    private readonly DispatcherTimer uiTimer;
    private readonly List<RecordingCatalogItem> allRecordings = [];
    private readonly Dictionary<string, RecordingListItemViewModel> recordingItemsById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TranscriptSearchHit> transcriptHitsById = new(StringComparer.Ordinal);
    private ApplicationSettings settings = new();
    private bool updatingPlaybackPosition;

    // Set while the user drags the playback position slider so the 40 ms UI timer does not fight the
    // drag by writing the play cursor back over it. The view relays Thumb.DragStarted/DragCompleted.
    private bool isScrubbingPlayback;
    private bool userStopRequested;
    private bool handlingAutoStop;

    [ObservableProperty]
    private AudioDeviceInfo? selectedMicrophone;

    [ObservableProperty]
    private AudioDeviceInfo? selectedOutputDevice;

    [ObservableProperty]
    private ProcessApplicationInfo? selectedApplication;

    [ObservableProperty]
    private ComputerAudioMode computerAudioMode;

    [ObservableProperty]
    private RecordingState currentState = RecordingState.Idle;

    [ObservableProperty]
    private string elapsedText = "00:00:00";

    [ObservableProperty]
    private float microphoneLevel;

    [ObservableProperty]
    private float computerLevel;

    [ObservableProperty]
    private string microphoneStatus = "Off";

    [ObservableProperty]
    private string computerStatus = "Off";

    [ObservableProperty]
    private string statusMessage = "Ready to record";

    [ObservableProperty]
    private string? selectionNotice;

    [ObservableProperty]
    private string? recoveryNotice;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? recordingDestination;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private double windowWidth = 1120;

    [ObservableProperty]
    private double windowHeight = 760;

    [ObservableProperty]
    private double windowLeft = double.NaN;

    [ObservableProperty]
    private double windowTop = double.NaN;

    [ObservableProperty]
    private WindowState windowState = WindowState.Normal;

    /// <summary>True while the main window is hidden to the notification area (not merely minimised).</summary>
    [ObservableProperty]
    private bool isHiddenToTray;

    [ObservableProperty]
    private RecordingCatalogItem? currentRecording;

    [ObservableProperty]
    private double playbackPositionSeconds;

    [ObservableProperty]
    private double playbackDurationSeconds = 1;

    [ObservableProperty]
    private string librarySearchText = string.Empty;

    [ObservableProperty]
    private RecordingSortOrder librarySortOrder = RecordingSortOrder.Newest;

    [ObservableProperty]
    private string librarySearchStatus = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<string> knownTags = RecordingTags.DefaultSuggestions;

    [ObservableProperty]
    private string newTagText = string.Empty;

    [ObservableProperty]
    private string recordingName = string.Empty;

    [ObservableProperty]
    private bool isSettingsVisible;

    /// <summary>
    /// "Light", "Dark" or "System". Applied the moment it changes so the choice is visible while
    /// the settings pane is still open, and persisted with the rest of the settings on close.
    /// </summary>
    [ObservableProperty]
    private string themeSetting = "Light";

    /// <summary>
    /// Which group of settings the settings pane shows. The section list binds this two-way through
    /// <c>EnumToBooleanConverter</c>, exactly as the computer-audio mode radio buttons do, so the
    /// pane needs no command of its own. It is deliberately not persisted: it is view state, not a
    /// setting.
    /// </summary>
    [ObservableProperty]
    private SettingsSection settingsSection = SettingsSection.Transcription;

    /// <summary>Whether the completed-recording card is showing the full-height Transcript tab instead of the Recording tab.</summary>
    [ObservableProperty]
    private bool isTranscriptTabSelected;

    [ObservableProperty]
    private bool autoTranscribeAfterRecording;

    [ObservableProperty]
    private bool recoverInterruptedRecordings = true;

    [ObservableProperty]
    private ComputeBackend selectedComputeBackend = ComputeBackend.Auto;

    [ObservableProperty]
    private string accelerationStatusText = "Acceleration has not been checked yet.";

    [ObservableProperty]
    private bool isCudaPackInstalled;

    [ObservableProperty]
    private bool isCudaPackBusy;

    [ObservableProperty]
    private string cudaPackStatusText = string.Empty;

    [ObservableProperty]
    private double cudaPackProgress;

    [ObservableProperty]
    private bool isCudaPackProgressIndeterminate;

    [ObservableProperty]
    private bool includePrereleaseUpdates;

    [ObservableProperty]
    private bool checkForUpdatesOnStartup;

    [ObservableProperty]
    private bool hasSavedUpdateToken;

    [ObservableProperty]
    private bool isUpdateBusy;

    [ObservableProperty]
    private string updateStatusText = "Check GitHub for a newer WhisperDesk. No account or token is needed.";

    [ObservableProperty]
    private double updateProgress;

    [ObservableProperty]
    private bool isUpdateProgressIndeterminate;

    public IReadOnlyList<ComputeBackend> ComputeBackends { get; } = Enum.GetValues<ComputeBackend>();

    public string BackendRestartNotice => "Backend changes take effect after restarting WhisperDesk.";

    /// <summary>Settings section title, one-line description and footer note (mock 5), following <see cref="SettingsSection"/>.</summary>
    public string SettingsSectionTitle => SettingsText.Title(SettingsSection);

    public string SettingsSectionDescription => SettingsText.Description(SettingsSection);

    public string SettingsFooterNote => SettingsText.FooterNote(SettingsSection);

    /// <summary>The Acceleration card's chip: the backend Whisper will use, with the GPU device index ("Vulkan · device 0").</summary>
    public string AccelerationChipText => SettingsText.AccelerationChip(activeBackend, Transcription.GpuDeviceIndex);

    private ComputeBackend activeBackend = ComputeBackend.Auto;

    public bool CanDownloadCudaPack => !IsCudaPackInstalled && !IsCudaPackBusy;

    public bool CanRemoveCudaPack => IsCudaPackInstalled && !IsCudaPackBusy;

    public bool CanCheckForUpdates => !IsUpdateBusy;

    public bool CanDownloadAndInstallUpdate => availableUpdate is not null && !IsUpdateBusy;

    public MainWindowViewModel(
        IAudioDeviceService deviceService,
        IProcessApplicationService processService,
        IRecordingService recordingService,
        IRecordingRecoveryService recoveryService,
        IPlaybackService playbackService,
        ISettingsStore settingsStore,
        IRecordingStorage recordingStorage,
        IRecordingImportService importService,
        IDesktopDialogService dialogService,
        IClipboardService clipboardService,
        ITranscriptRepository transcriptRepository,
        IAccelerationManager accelerationManager,
        IAccelerationPackManager accelerationPackManager,
        IUpdateCredentialStore updateCredentialStore,
        IUpdateService updateService,
        ITranscriptSearchIndex searchIndex,
        AppVersionInfo appVersionInfo,
        TranscriptionViewModel transcription,
        ILogger<MainWindowViewModel> logger,
        // Optional so the headless tests can construct this view model without a WPF application;
        // with no service the theme simply is not switched.
        IThemeService? themeService = null,
        // Optional for the same reason: tests have no window to flash.
        IWindowAlertService? windowAlertService = null,
        // Optional too: without one the recorder simply has no idle meters.
        IInputLevelMonitor? inputLevelMonitor = null,
        // Optional too: without one the player simply has no waveform.
        IWaveformService? waveformService = null,
        // Optional too: only the updater hand-off needs it, and a fresh one is harmless in tests.
        IAppLifetime? appLifetime = null,
        // Optional too: only the 30 s "Test Mic" timeout reads it, and tests move it by hand.
        TimeProvider? timeProvider = null,
        // Optional too: without one there are simply no global hotkeys.
        IGlobalHotkeyService? globalHotkeyService = null,
        // Optional too: without one old recordings are simply never compressed.
        IRecordingCompressionScheduler? compressionScheduler = null,
        // Optional too: without one the library simply offers no batch transcription.
        TranscriptionQueueService? transcriptionQueue = null,
        // Optional too: without one the Voices settings simply list nothing.
        IVoiceprintStore? voiceprintStore = null)
    {
        Voices = new VoicesSettingsViewModel(voiceprintStore, dialogService, logger);
        hotkeyService = globalHotkeyService;
        this.compressionScheduler = compressionScheduler;
        compressionDispatcher = Dispatcher.CurrentDispatcher;
        if (compressionScheduler is not null)
        {
            compressionScheduler.RecordingFilesChanged += OnCompressionFilesChanged;
            compressionScheduler.StatusChanged += OnCompressionStatusChanged;
            CompressionStatusText = compressionScheduler.StatusText;
        }

        RecordHotkey = new HotkeySettingViewModel(
            HotkeyAction.ToggleRecording,
            "Start / stop recording",
            "Works from any application, including while WhisperDesk is hidden in the notification area.",
            DefaultRecordGesture,
            OnHotkeySettingChanged);
        MarkerHotkey = new HotkeySettingViewModel(
            HotkeyAction.AddMarker,
            "Add marker",
            "Drops a marker at the current moment of the recording in progress.",
            DefaultMarkerGesture,
            OnHotkeySettingChanged);
        if (hotkeyService is not null)
        {
            hotkeyService.HotkeyPressed += OnGlobalHotkeyPressed;
            hotkeyService.StatusChanged += OnGlobalHotkeyStatusChanged;
        }

        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.appLifetime = appLifetime ?? new AppLifetime();
        this.waveformService = waveformService;
        this.inputMonitor = inputLevelMonitor;
        this.themeService = themeService;
        this.windowAlertService = windowAlertService;
        this.deviceService = deviceService;
        this.processService = processService;
        this.recordingService = recordingService;
        this.recoveryService = recoveryService;
        this.playbackService = playbackService;
        this.settingsStore = settingsStore;
        this.recordingStorage = recordingStorage;
        this.importService = importService;
        this.dialogService = dialogService;
        this.clipboardService = clipboardService;
        this.transcriptRepository = transcriptRepository;
        this.accelerationManager = accelerationManager;
        this.accelerationPackManager = accelerationPackManager;
        this.updateCredentialStore = updateCredentialStore;
        this.updateService = updateService;
        this.searchIndex = searchIndex;
        this.appVersionInfo = appVersionInfo;
        Transcription = transcription;
        MicrophoneSource = new LiveSourceViewModel(RecordingSourceKind.Microphone, deviceService, recordingService, logger);
        ComputerSource = new LiveSourceViewModel(RecordingSourceKind.ComputerAudio, deviceService, recordingService, logger);
        MicrophoneSource.SetComputerCompanion(ComputerSource);
        MicrophoneSource.Disconnected += OnSourceDisconnected;
        ComputerSource.Disconnected += OnSourceDisconnected;
        Transcription.PropertyChanged += OnTranscriptionPropertyChanged;
        Transcription.TranscriptSaved += OnTranscriptSaved;
        Transcription.TranscriptionCompleted += OnTranscriptionCompleted;
        this.logger = logger;
        AttachTranscriptionQueue(transcriptionQueue);

        uiTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(40),
        };
        uiTimer.Tick += (_, _) => RefreshLiveValues();
    }

    /// <summary>
    /// A persistent warning above the live recording while a source has lost its device (null otherwise).
    /// </summary>
    [ObservableProperty]
    private string? recordingAlertText;

    public ObservableCollection<AudioDeviceInfo> Microphones { get; } = [];

    public ObservableCollection<AudioDeviceInfo> OutputDevices { get; } = [];

    public ObservableCollection<ProcessApplicationInfo> Applications { get; } = [];

    public ObservableCollection<RecordingListItemViewModel> Recordings { get; } = [];

    public ObservableCollection<TagFilterViewModel> TagFilters { get; } = [];

    /// <summary>Every tag in the library with its recording count, for the Settings tag manager.</summary>
    public ObservableCollection<TagManagerItemViewModel> ManagedTags { get; } = [];

    /// <summary>The Settings, Voices section: remembered voice fingerprints with rename and delete.</summary>
    public VoicesSettingsViewModel Voices { get; }

    public bool HasManagedTags => ManagedTags.Count > 0;

    public bool HasNoManagedTags => ManagedTags.Count == 0;

    /// <summary>Result of the last tag-manager rename/delete (success or partial failure); empty when none.</summary>
    [ObservableProperty]
    private string tagManagerMessage = string.Empty;

    /// <summary>Tag renames and deletes rewrite many recordings, so they wait for any other operation.</summary>
    public bool CanManageTags => !IsBusy && !Transcription.IsBusy;

    public ObservableCollection<string> CurrentRecordingTags { get; } = [];

    public IReadOnlyList<RecordingSortOption> SortOrders { get; } =
    [
        new(RecordingSortOrder.Newest, "Newest first"),
        new(RecordingSortOrder.Oldest, "Oldest first"),
    ];

    /// <summary>The sort button's label: the current order in one word.</summary>
    public string SortOrderLabel => LibrarySortOrder == RecordingSortOrder.Oldest ? "Oldest" : "Newest";

    /// <summary>The sidebar line under the search box: library size, or how many recordings match.</summary>
    public string LibraryStatusLine => LibrarySearchStatus == "Indexing transcripts…"
        ? LibrarySearchStatus
        : RecorderText.LibraryStatus(Recordings.Count, allRecordings.Count, LibrarySearchText, HasSelectedTagFilters);

    // ---- Recorder setup: the chips and the idle input meters ------------------------------------------

    /// <summary>The microphone card's chip: "On" with a real microphone selected, "Off" otherwise.</summary>
    public bool IsMicrophoneOn => SelectedMicrophone is { IsNone: false };

    public string MicrophoneChipText => IsMicrophoneOn ? "On" : "Off";

    /// <summary>The computer-audio card's chip, named for the mode.</summary>
    public string ComputerModeLabel => RecorderText.ComputerModeLabel(ComputerAudioMode);

    public bool IsComputerAudioOn => ComputerAudioMode != ComputerAudioMode.None;

    /// <summary>The idle microphone meter's fill, 0..1 on the −60..0 dB scale.</summary>
    [ObservableProperty]
    private double microphoneIdleFraction;

    /// <summary>The idle microphone meter's dB label ("−18"), or a dash while it has no live source.</summary>
    [ObservableProperty]
    private string microphoneIdleText = "—";

    /// <summary>
    /// The "Test Mic" toggle. Off at every launch (never persisted); while on, the idle microphone meter
    /// runs. It ends itself after <see cref="MicTestDuration"/>, when the setup view is hidden, the window
    /// is minimised or hidden to the tray, a recording starts, or no usable microphone is selected.
    /// </summary>
    [ObservableProperty]
    private bool isMicTestActive;

    /// <summary>The toggle needs a real, available microphone to listen to.</summary>
    public bool CanToggleMicTest => SelectedMicrophone is { IsNone: false, IsAvailable: true, Id: not null };

    [RelayCommand(CanExecute = nameof(CanToggleMicTest))]
    private void ToggleMicTest() => IsMicTestActive = !IsMicTestActive;

    partial void OnIsMicTestActiveChanged(bool value)
    {
        if (value)
        {
            micTestStartedAt = timeProvider.GetTimestamp();
        }
        else
        {
            MicrophoneIdleFraction = 0;
            MicrophoneIdleText = "\u2014";
        }

        RefreshInputMonitor();
    }

    [RelayCommand]
    private void DismissSelectionNotice() => SelectionNotice = null;

    [ObservableProperty]
    private double computerIdleFraction;

    [ObservableProperty]
    private string computerIdleText = "—";

    // ---- Recording in progress -------------------------------------------------------------------------

    /// <summary>A capture is starting, running or stopping, whatever else the window is showing.</summary>
    public bool IsCaptureActive => CurrentState is RecordingState.Preparing or RecordingState.Recording or RecordingState.Stopping;

    [ObservableProperty]
    private IReadOnlyList<LevelBar> microphoneLevelBars = [];

    [ObservableProperty]
    private IReadOnlyList<LevelBar> computerLevelBars = [];

    [ObservableProperty]
    private string microphoneDbText = RecorderText.DecibelReadout(0f);

    [ObservableProperty]
    private string computerDbText = RecorderText.DecibelReadout(0f);

    [ObservableProperty]
    private string microphoneLiveLabel = "Microphone";

    [ObservableProperty]
    private string computerLiveLabel = "Computer";

    [ObservableProperty]
    private string liveRecordingName = "New recording";

    [ObservableProperty]
    private string capturingSummary = "Capturing";

    /// <summary>
    /// Completes when the whole debounced "search names and transcripts" pipeline for the current
    /// <see cref="LibrarySearchText"/> has settled — the 250 ms debounce, waiting for any in-flight
    /// index refresh, running the search, and applying its results to <see cref="Recordings"/>. Also
    /// used by the current-recording re-index path so tests can await either trigger deterministically
    /// instead of sleeping.
    /// </summary>
    public Task LibrarySearchCompletion { get; private set; } = Task.CompletedTask;

    public TranscriptionViewModel Transcription { get; }

    /// <summary>The microphone row of the recording view, with its mid-recording device picker.</summary>
    public LiveSourceViewModel MicrophoneSource { get; }

    /// <summary>The computer-audio row of the recording view, with its mid-recording device picker.</summary>
    public LiveSourceViewModel ComputerSource { get; }

    public bool IsSystemMode => ComputerAudioMode == ComputerAudioMode.System;

    public bool IsProcessMode => ComputerAudioMode == ComputerAudioMode.Process;

    public bool IsSourceSelectionEnabled => !IsBusy && CurrentState is RecordingState.Idle or RecordingState.Completed or RecordingState.Error;

    public bool IsSetupVisible => !IsSettingsVisible && CurrentRecording is null &&
        CurrentState is not (RecordingState.Preparing or RecordingState.Recording or RecordingState.Stopping);

    public bool IsRecordingVisible => !IsSettingsVisible &&
        CurrentState is RecordingState.Preparing or RecordingState.Recording or RecordingState.Stopping;

    public bool IsCompletedVisible => !IsSettingsVisible && CurrentRecording is not null &&
        CurrentState is not (RecordingState.Preparing or RecordingState.Recording or RecordingState.Stopping);

    public bool IsMainViewVisible => !IsSettingsVisible;

    /// <summary>The completed-recording card's Recording tab: playback, name, tags and transcription settings.</summary>
    public bool IsRecordingDetailsVisible => IsCompletedVisible && !IsTranscriptTabSelected;

    /// <summary>The completed-recording card's full-height Transcript tab.</summary>
    public bool IsTranscriptPaneVisible => IsCompletedVisible && IsTranscriptTabSelected;

    /// <summary>The existing scrolling recording-details column, hidden while the transcript pane fills the window.</summary>
    public bool IsScrollingContentVisible => !IsTranscriptPaneVisible;

    public bool CanRecord =>
        IsSetupVisible &&
        IsSourceSelectionEnabled &&
        !Transcription.IsBusy &&
        AreSourcesReadyToRecord;

    /// <summary>The selected sources are enough to start a capture (the part of <see cref="CanRecord"/> that is about devices).</summary>
    private bool AreSourcesReadyToRecord =>
        IsSupportedOperatingSystem &&
        ((SelectedMicrophone is { IsNone: false, IsAvailable: true, Id: not null }) || ComputerAudioMode != ComputerAudioMode.None) &&
        (!IsSystemMode || SelectedOutputDevice is { IsAvailable: true, Id: not null }) &&
        (!IsProcessMode || SelectedApplication is not null);

    // ---- Start / stop from the tray menu and the global hotkeys -----------------------------------------

    /// <summary>Raised when a tray or hotkey action needs the user to see the window (for example a transcription is blocking recording).</summary>
    public event EventHandler? ShowWindowRequested;

    /// <summary>A recording is being prepared or running, so the tray item and hotkey will stop it.</summary>
    public bool IsRecordingInProgress => CurrentState is RecordingState.Preparing or RecordingState.Recording;

    /// <summary>
    /// A recording can be started from the tray or a hotkey. Unlike <see cref="CanRecord"/> this does not
    /// need the setup view to be on screen: a finished recording or the Settings pane left open is put
    /// away first, exactly as New recording does.
    /// </summary>
    public bool CanStartRecordingFromShortcut =>
        !IsBusy &&
        CurrentState is RecordingState.Idle or RecordingState.Completed or RecordingState.Error &&
        !Transcription.IsBusy &&
        AreSourcesReadyToRecord;

    /// <summary>
    /// The tray item is clickable while recording (to stop), when a recording can start, and also when
    /// only a running transcription is in the way: clicking then shows the window with the explanation.
    /// </summary>
    public bool CanToggleRecording =>
        IsRecordingInProgress ||
        CanStartRecordingFromShortcut ||
        (!IsBusy && Transcription.IsBusy && CurrentState is RecordingState.Idle or RecordingState.Completed or RecordingState.Error && AreSourcesReadyToRecord);

    public string ToggleRecordingLabel => IsRecordingInProgress || CurrentState == RecordingState.Stopping ? "Stop recording" : "Start recording";

    /// <summary>
    /// What the tray item and the record hotkey do: stop a running recording, otherwise start one with
    /// the current recorder settings (the same path as the Record button). While a transcription is
    /// running the window is shown instead, so the user sees why recording is unavailable.
    /// </summary>
    [RelayCommand]
    private async Task ToggleRecordingAsync()
    {
        if (IsBusy || CurrentState == RecordingState.Stopping)
        {
            return;
        }

        if (IsRecordingInProgress)
        {
            await StopRecordingAsync();
            return;
        }

        if (!CanStartRecordingFromShortcut)
        {
            if (Transcription.IsBusy && !IsCaptureActive)
            {
                ShowWindowRequested?.Invoke(this, EventArgs.Empty);
            }

            return;
        }

        if (IsSettingsVisible)
        {
            await CloseSettingsAsync();
        }

        if (CurrentRecording is not null)
        {
            NewRecording();
        }

        await StartRecordingAsync();
    }

    /// <summary>
    /// Adds a marker at the current moment of the recording in progress (the elapsed time the live view
    /// shows). A no-op unless a recording is in progress. The service keeps it in memory and writes it
    /// into <c>recording.json</c> when the recording is finalized.
    /// </summary>
    [RelayCommand]
    private void AddMarker()
    {
        if (CurrentState != RecordingState.Recording)
        {
            return;
        }

        if (recordingService.AddMarker() is not null)
        {
            RefreshLiveValues();
        }
    }

    /// <summary>The tray's "Add marker" item is enabled only while a recording is in progress.</summary>
    public bool CanAddMarker => CurrentState == RecordingState.Recording;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MarkerCountText))]
    [NotifyPropertyChangedFor(nameof(HasMarkersInRecording))]
    private int markerCount;

    /// <summary>The live view's confirmation, for example "3 markers".</summary>
    public string MarkerCountText => MarkerCount == 1 ? "1 marker" : $"{MarkerCount} markers";

    public bool HasMarkersInRecording => MarkerCount > 0;

    /// <summary>The open completed recording's markers, shown in the Transcript tab.</summary>
    public ObservableCollection<RecordingMarkerViewModel> Markers { get; } = [];

    public bool HasMarkers => Markers.Count > 0;

    public bool HasNoMarkers => Markers.Count == 0;

    /// <summary>Marker positions in seconds, for the waveform's ticks.</summary>
    [ObservableProperty]
    private IReadOnlyList<double> markerPositionsSeconds = [];

    private void ResyncMarkers()
    {
        Markers.Clear();
        if (CurrentRecording is not null)
        {
            foreach (var marker in CurrentRecording.Metadata.Markers.OrderBy(marker => marker.OffsetMs))
            {
                Markers.Add(new RecordingMarkerViewModel(marker));
            }
        }

        MarkerPositionsSeconds = Markers.Select(marker => marker.OffsetMs / 1000d).ToArray();
        OnPropertyChanged(nameof(HasMarkers));
        OnPropertyChanged(nameof(HasNoMarkers));
    }

    /// <summary>Seeks playback to the marker, through the same seek the waveform and skip buttons use.</summary>
    [RelayCommand]
    private void SeekMarker(RecordingMarkerViewModel? marker)
    {
        if (marker is null || CurrentRecording is null)
        {
            return;
        }

        var end = playbackService.Duration;
        var target = TimeSpan.FromMilliseconds(marker.OffsetMs);
        playbackService.Seek(end > TimeSpan.Zero && target > end ? end : target);
        RefreshPlaybackValues();
    }

    /// <summary>Saves an edited label (called when the label box loses focus or Enter is pressed).</summary>
    [RelayCommand]
    private async Task CommitMarkerLabelAsync(RecordingMarkerViewModel? marker)
    {
        if (marker is null || CurrentRecording is null || !Markers.Contains(marker))
        {
            return;
        }

        var saved = CurrentRecording.Metadata.Markers.FirstOrDefault(candidate => candidate.OffsetMs == marker.OffsetMs);
        var edited = marker.ToMarker();
        if (saved is not null && string.Equals(saved.Label, edited.Label, StringComparison.Ordinal))
        {
            return;
        }

        await PersistMarkersAsync(resyncOnSuccess: false);
    }

    [RelayCommand]
    private async Task DeleteMarkerAsync(RecordingMarkerViewModel? marker)
    {
        if (marker is null || CurrentRecording is null || !Markers.Remove(marker))
        {
            return;
        }

        await PersistMarkersAsync(resyncOnSuccess: true);
    }

    private async Task PersistMarkersAsync(bool resyncOnSuccess)
    {
        var recording = CurrentRecording;
        if (recording is null)
        {
            return;
        }

        var failed = false;
        try
        {
            await recordingStorage.SetMarkersAsync(recording, Markers.Select(item => item.ToMarker()).ToArray());
        }
        catch (Exception exception)
        {
            failed = true;
            ErrorMessage = $"Markers could not be saved: {exception.Message}";
            logger.LogError(exception, "Saving markers for {RecordingId} failed", recording.Metadata.Id);
        }

        // On failure the write was reverted in memory, so show what is actually stored. A label edit
        // that succeeded keeps its rows (the user may already be typing in the next one).
        if ((failed || resyncOnSuccess) && ReferenceEquals(recording, CurrentRecording))
        {
            ResyncMarkers();
        }
    }

    public const string DefaultRecordHotkeyText = "Ctrl+Alt+R";

    public const string DefaultMarkerHotkeyText = "Ctrl+Alt+M";

    private static readonly HotkeyGesture DefaultRecordGesture = HotkeyGesture.TryParse(DefaultRecordHotkeyText)!;

    private static readonly HotkeyGesture DefaultMarkerGesture = HotkeyGesture.TryParse(DefaultMarkerHotkeyText)!;

    /// <summary>Settings → Shortcuts: the start/stop recording hotkey.</summary>
    public HotkeySettingViewModel RecordHotkey { get; }

    /// <summary>Settings → Shortcuts: the add-marker hotkey.</summary>
    public HotkeySettingViewModel MarkerHotkey { get; }

    /// <summary>Both hotkey rows, in display order.</summary>
    public IReadOnlyList<HotkeySettingViewModel> Hotkeys => [RecordHotkey, MarkerHotkey];

    /// <summary>Why the last shortcut capture was refused; empty when it was accepted.</summary>
    [ObservableProperty]
    private string hotkeyMessage = string.Empty;

    /// <summary>
    /// Sets a hotkey from a captured key press (Win32 modifier flags and a virtual-key code). A combination
    /// that is not allowed, or that the other hotkey already uses, is refused with a message.
    /// </summary>
    public void CaptureHotkey(HotkeySettingViewModel setting, int modifiers, int virtualKey)
    {
        ArgumentNullException.ThrowIfNull(setting);
        var gesture = HotkeyGesture.TryCreate(modifiers, virtualKey);
        if (gesture is null)
        {
            HotkeyMessage = "Use Ctrl, Alt or Windows together with a letter, number, function key or navigation key.";
            return;
        }

        var other = ReferenceEquals(setting, RecordHotkey) ? MarkerHotkey : RecordHotkey;
        if (other.IsEnabled && other.Gesture == gesture)
        {
            HotkeyMessage = $"{gesture.Format()} is already used by \"{other.Title}\".";
            return;
        }

        HotkeyMessage = string.Empty;
        setting.Gesture = gesture;
    }

    [RelayCommand]
    private void ResetHotkey(HotkeySettingViewModel? setting)
    {
        if (setting is not null)
        {
            CaptureHotkey(setting, (int)setting.DefaultGesture.Modifiers, setting.DefaultGesture.VirtualKey);
        }
    }

    private void LoadHotkeySettings()
    {
        RecordHotkey.Load(HotkeyGesture.TryParse(settings.HotkeyRecordGesture) ?? DefaultRecordGesture, settings.HotkeyRecordEnabled);
        MarkerHotkey.Load(HotkeyGesture.TryParse(settings.HotkeyMarkerGesture) ?? DefaultMarkerGesture, settings.HotkeyMarkerEnabled);

        // Two hotkeys on one combination cannot both register; the second falls back to its default.
        if (RecordHotkey.IsEnabled && MarkerHotkey.IsEnabled && RecordHotkey.Gesture == MarkerHotkey.Gesture)
        {
            MarkerHotkey.Load(DefaultMarkerGesture, enabled: true);
        }

        ApplyHotkey(RecordHotkey);
        ApplyHotkey(MarkerHotkey);
    }

    private void ApplyHotkey(HotkeySettingViewModel setting)
    {
        setting.Status = hotkeyService is null
            ? HotkeyStatus.Off
            : hotkeyService.Configure(setting.Action, setting.IsEnabled ? setting.Gesture : null);
    }

    private void OnHotkeySettingChanged(HotkeySettingViewModel setting) => ApplyHotkey(setting);

    private void OnGlobalHotkeyStatusChanged(object? sender, EventArgs e)
    {
        _ = sender;
        _ = e;
        if (hotkeyService is null)
        {
            return;
        }

        RecordHotkey.Status = hotkeyService.GetStatus(RecordHotkey.Action);
        MarkerHotkey.Status = hotkeyService.GetStatus(MarkerHotkey.Action);
    }

    private void OnGlobalHotkeyPressed(object? sender, HotkeyPressedEventArgs e)
    {
        _ = sender;
        switch (e.Action)
        {
            case HotkeyAction.ToggleRecording:
                ToggleRecordingCommand.Execute(null);
                break;
            case HotkeyAction.AddMarker:
                AddMarkerCommand.Execute(null);
                break;
        }
    }

    // ---- Compressing old recordings to FLAC (Settings → Storage) ----------------------------------------

    /// <summary>"Compress recordings older than N days" (lossless FLAC, about half the size).</summary>
    [ObservableProperty]
    private bool compressOldRecordings = true;

    /// <summary>N in "older than N days"; clamped to 1-365 wherever it is used or saved.</summary>
    [ObservableProperty]
    private int compressAfterDays = RecordingCompressionPolicy.DefaultDays;

    /// <summary>The last background pass in plain words, or why none has run (for example no FLAC encoder).</summary>
    [ObservableProperty]
    private string compressionStatusText = RecordingCompressionScheduler.IdleStatusText;

    partial void OnCompressOldRecordingsChanged(bool value)
    {
        if (value && compressionScheduler is not null && compressionStarted)
        {
            compressionScheduler.RequestRun();
        }
    }

    // ICompressionHost. The scheduler polls these from a background thread; each is a single field read.
    bool ICompressionHost.IsEnabled => CompressOldRecordings;

    int ICompressionHost.OlderThanDays => CompressAfterDays;

    /// <summary>
    /// Nothing else needs the disk or CPU: no recording is being prepared, made or stopped, nothing
    /// transcribes or downloads, and no library action runs. Compression pauses the moment this turns false.
    /// </summary>
    bool ICompressionActivityGate.IsIdle =>
        !IsBusy &&
        !Transcription.IsBusy &&
        !(transcriptionQueue?.IsActive ?? false) &&
        CurrentState is RecordingState.Idle or RecordingState.Completed or RecordingState.Error;

    string? ICompressionActivityGate.OpenRecordingId => CurrentRecording?.Metadata.Id;

    private bool compressionStarted;

    private void OnCompressionStatusChanged(object? sender, EventArgs e)
    {
        _ = sender;
        _ = e;
        if (compressionScheduler is { } scheduler)
        {
            compressionDispatcher.BeginInvoke(() => CompressionStatusText = scheduler.StatusText);
        }
    }

    private void OnCompressionFilesChanged(object? sender, RecordingFilesChangedEventArgs e)
    {
        _ = sender;
        compressionDispatcher.BeginInvoke(() => ApplyCompressedFileNames(e));
    }

    /// <summary>
    /// Makes the in-memory copies of a recording's metadata follow a track that was just switched from WAV to
    /// FLAC on disk, so a later rename, tag or marker edit (which saves the whole metadata object) cannot
    /// write the deleted WAV name back.
    /// </summary>
    public void ApplyCompressedFileNames(RecordingFilesChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        foreach (var recording in allRecordings.Append(CurrentRecording).OfType<RecordingCatalogItem>()
                     .Where(item => string.Equals(item.Metadata.Id, change.RecordingId, StringComparison.Ordinal)))
        {
            if (change.MicrophoneFile is not null)
            {
                recording.Metadata.Microphone.File = change.MicrophoneFile;
            }

            if (change.ComputerFile is not null)
            {
                recording.Metadata.ComputerAudio.File = change.ComputerFile;
            }

            if (change.MixFile is not null)
            {
                recording.Metadata.MixFile = change.MixFile;
            }
        }
    }

    public bool IsSupportedOperatingSystem => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    public string PlatformMessage => IsSupportedOperatingSystem
        ? string.Empty
        : "WhisperDesk requires Windows 10 build 19041 or later for per-application audio capture.";

    public string PlaybackPositionText => TranscriptSegmentViewModel.FormatTimestamp(TimeSpan.FromSeconds(PlaybackPositionSeconds));

    public string PlaybackDurationText => TimeSpan.FromSeconds(PlaybackDurationSeconds) is { } length && length.TotalHours >= 1
        ? length.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
        : TimeSpan.FromSeconds(PlaybackDurationSeconds).ToString(@"mm\:ss", CultureInfo.InvariantCulture);

    public string CompletedDurationText => CurrentRecording is null ? "0:00" : RecordingListItemViewModel.FormatDuration(CurrentRecording.Duration);

    public string PlayPauseLabel => playbackService.IsPlaying ? "❚❚  Pause" : "▶  Play";

    /// <summary>Whether audio is playing, so the player's round button can show pause instead of play.</summary>
    public bool IsPlaybackPlaying => playbackService.IsPlaying;

    /// <summary>"02:18 / 05:09" under the waveform.</summary>
    public string PlaybackClockText => CompletedRecordingText.ClockPair(
        TimeSpan.FromSeconds(PlaybackPositionSeconds),
        TimeSpan.FromSeconds(PlaybackDurationSeconds));

    /// <summary>The file being played, shown at the right of the player ("mix.wav", or the imported file's managed copy).</summary>
    public string PlaybackFileName => CurrentRecording is null ? string.Empty : Path.GetFileName(CurrentRecording.MixPath);

    /// <summary>The completed sheet's meta line: date, length, sources and (with a transcript) speakers.</summary>
    public string CompletedMetaLine => CurrentRecording is null
        ? string.Empty
        : CompletedRecordingText.MetaLine(
            CurrentRecording.Metadata,
            CurrentRecording.Duration,
            Transcription.Transcript is { Speakers.Count: > 0 } transcript ? transcript.Speakers.Count : null);

    /// <summary>The transcript toolbar's line under the title: length, speakers and the model that produced the transcript.</summary>
    public string TranscriptMetaLine => CurrentRecording is null
        ? string.Empty
        : CompletedRecordingText.TranscriptMetaLine(
            CurrentRecording.Duration,
            Transcription.Transcript is { Speakers.Count: > 0 } transcript ? transcript.Speakers.Count : null,
            Transcription.Transcript is { } produced
                ? Transcription.Models.FirstOrDefault(model => model.Model == produced.Model)?.DisplayName
                : null);

    /// <summary>The footer's list of the recording's files that exist on disk.</summary>
    [ObservableProperty]
    private string completedFilesLine = string.Empty;

    /// <summary>The title is being renamed in place (the pencil button was pressed).</summary>
    [ObservableProperty]
    private bool isRenamingRecording;

    /// <summary>The "+ Add a tag" chip has been opened into its editable combo.</summary>
    [ObservableProperty]
    private bool isAddingTag;

    /// <summary>Peak values (0..1) for the player's waveform; empty until the background scan finishes.</summary>
    [ObservableProperty]
    private IReadOnlyList<float> waveformPeaks = [];

    /// <summary>Completes when the waveform scan for the open recording has settled (for tests).</summary>
    public Task WaveformCompletion { get; private set; } = Task.CompletedTask;

    /// <summary>How many peak buckets are requested per recording; the view resamples them to its bar count.</summary>
    public const int WaveformBucketCount = 600;

    /// <summary>How far the back / forward buttons move the play position.</summary>
    public static readonly TimeSpan SkipInterval = TimeSpan.FromSeconds(15);

    public bool CanRenameRecording => CurrentRecording is not null && !IsBusy &&
        !string.IsNullOrWhiteSpace(RecordingName) &&
        !string.Equals(RecordingName.Trim(), CurrentRecording.DisplayName, StringComparison.Ordinal);

    public bool CanDeleteRecording =>
        CurrentRecording is not null && !IsBusy && !Transcription.IsBusy && !Transcription.IsOpenRecordingInQueue;

    public bool CanImportRecording => !IsBusy && IsSourceSelectionEnabled;

    public bool IsLibraryActionEnabled => !IsBusy;

    public bool CanEditTags => CurrentRecording is not null && !IsBusy;

    public bool HasTagFilters => TagFilters.Count > 0;

    public bool HasSelectedTagFilters => TagFilters.Any(filter => filter.IsSelected);

    public string RecordingsPath => recordingStorage.Paths.RecordingsDirectory;

    public string ModelsPath => recordingStorage.Paths.ModelsDirectory;

    public string LogsPath => recordingStorage.Paths.LogsDirectory;

    public string LogRetentionText => "Diagnostic logs are kept for 14 days and then deleted automatically.";

    public string AppVersion => appVersionInfo.DisplayVersion;

    public string OperatingSystemText => System.Runtime.InteropServices.RuntimeInformation.OSDescription;

    public string ArchitectureText => Environment.Is64BitProcess ? "x64" : "x86";

    public string LicenseStatusText =>
        "MIT License. Third-party notices are in THIRD-PARTY-NOTICES.txt in the install folder.";

    public async Task InitializeAsync()
    {
        IsBusy = true;
        try
        {
            settings = await settingsStore.LoadAsync();
            await Transcription.LoadRecordingAsync(null, GetPreferredTranscriptionModel(), settings.TranscriptionLanguage);
            if (Enum.TryParse<TranscriptExportFormat>(settings.DefaultExportFormat, ignoreCase: true, out var exportFormat))
            {
                Transcription.SelectedExportFormat = exportFormat;
            }

            WindowWidth = settings.WindowWidth is >= 840 ? settings.WindowWidth.Value : 1120;
            WindowHeight = settings.WindowHeight is >= 620 ? settings.WindowHeight.Value : 760;
            RestoreWindowPlacement();
            ComputerAudioMode = settings.ComputerAudioMode;
            LibrarySortOrder = settings.LibrarySortOrder;
            AutoTranscribeAfterRecording = settings.AutomaticallyTranscribeAfterRecording;
            RecoverInterruptedRecordings = settings.RecoverInterruptedRecordingsOnStartup;
            CompressOldRecordings = settings.CompressOldRecordings;
            CompressAfterDays = RecordingCompressionPolicy.ClampDays(settings.CompressAfterDays);
            // Assigned without re-applying: App already applied this theme before the window was
            // created, and OnThemeSettingChanged only fires for a real change.
            ThemeSetting = settings.Theme;
            SelectedComputeBackend = Enum.TryParse<ComputeBackend>(settings.ComputeBackend, ignoreCase: true, out var backend)
                ? backend
                : ComputeBackend.Auto;
            Transcription.GpuDeviceIndex = Math.Max(0, settings.GpuDeviceIndex);
            Transcription.ThreadCount = Math.Max(0, settings.TranscriptionThreadCount);
            Transcription.UseFlashAttention = settings.UseFlashAttention;
            Transcription.IdentifySpeakers = settings.IdentifySpeakers;
            Transcription.ExpectedSpeakerCount = Math.Max(0, settings.ExpectedSpeakerCount);
            Transcription.SpeakerMatchThreshold = Math.Clamp(settings.SpeakerMatchThreshold, 0.3, 0.9);
            Transcription.IsSpeakerView = !string.Equals(settings.TranscriptViewMode, "Segments", StringComparison.OrdinalIgnoreCase);
            Transcription.TranscriptFontSize = Math.Clamp(settings.TranscriptFontSize, 12, 24);
            Transcription.ShowTimestamps = settings.ShowTranscriptTimestamps;
            IncludePrereleaseUpdates = settings.IncludePrereleaseUpdates;
            CheckForUpdatesOnStartup = settings.CheckForUpdatesOnStartup;
            LoadHotkeySettings();
            RefreshAccelerationStatus();
            await RefreshDevicesCoreAsync(usePersistedSelection: true);
            await RefreshApplicationsCoreAsync();
            await RecoverInterruptedRecordingsAsync();
            await RefreshHistoryAsync();

            // Observed here (rather than left to whichever test or user action happens to await
            // LibrarySearchCompletion first) so the transcript search index is guaranteed ready by
            // the time initialization completes: RefreshSearchIndexAsync never throws (it logs and
            // swallows internally), so this can never fail startup.
            if (searchIndexRefresh is not null)
            {
                await searchIndexRefresh;
            }

            var savedToken = await updateCredentialStore.LoadAsync();
            HasSavedUpdateToken = savedToken is not null;
            if (HasSavedUpdateToken && !CheckForUpdatesOnStartup)
            {
                UpdateStatusText = "Optional GitHub token saved. Update checks are manual unless startup checks are enabled.";
            }
            if (!IsSupportedOperatingSystem)
            {
                ErrorMessage = PlatformMessage;
            }
        }
        catch (Exception exception)
        {
            ErrorMessage = $"WhisperDesk could not initialize: {exception.Message}";
            logger.LogError(exception, "Application initialization failed");
        }
        finally
        {
            IsBusy = false;
            NotifyDerivedProperties();

            // Start the live-value pump no matter how initialization went: a failure above must never
            // leave the UI frozen with stale metering and elapsed time.
            uiTimer.Start();
        }

        // After recovery and the library load: old recordings are compressed in the background, only while idle.
        if (compressionScheduler is not null)
        {
            compressionStarted = true;
            compressionScheduler.Start(this);
        }

        // Deliberately not awaited: a slow or black-hole GitHub connection must not delay the window
        // becoming visible and responsive. The method observes all of its own exceptions.
        if (CheckForUpdatesOnStartup)
        {
            _ = RunStartupUpdateCheckAsync();
        }
    }

    private async Task RunStartupUpdateCheckAsync()
    {
        try
        {
            var token = await updateCredentialStore.LoadAsync();
            HasSavedUpdateToken = token is not null;
            await CheckForUpdatesCoreAsync(token);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Startup update check failed");
        }
    }

    private async Task RecoverInterruptedRecordingsAsync()
    {
        if (!settings.RecoverInterruptedRecordingsOnStartup)
        {
            return;
        }

        try
        {
            // Guarded independently of the rest of InitializeAsync: a recovery failure must never prevent
            // uiTimer.Start() from running (the exact regression shape the checkpoint-2 review caught).
            var outcome = await recoveryService.RecoverInterruptedRecordingsAsync();
            if (outcome.RecoveredCount > 0)
            {
                RecoveryNotice = outcome.RecoveredCount == 1
                    ? "Recovered 1 interrupted recording."
                    : $"Recovered {outcome.RecoveredCount} interrupted recordings.";
            }

            if (outcome.FailedCount > 0)
            {
                var failedNotice = outcome.FailedCount == 1
                    ? "1 interrupted recording had no usable audio and was marked as an error."
                    : $"{outcome.FailedCount} interrupted recordings had no usable audio and were marked as errors.";
                RecoveryNotice = RecoveryNotice is null ? failedNotice : $"{RecoveryNotice} {failedNotice}";
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Startup recovery of interrupted recordings failed");
        }
    }

    public async Task ShutdownAsync(Rect restoreBounds, bool maximized)
    {
        uiTimer.Stop();
        userStopRequested = true;
        if (compressionScheduler is not null)
        {
            // Cancels any pass in flight (its files roll back to a consistent state) before anything else shuts down.
            try
            {
                await compressionScheduler.StopAsync();
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Stopping background compression failed");
            }
        }

        if (transcriptionQueue is not null)
        {
            // The queue is in memory only: shutting down drops it and stops the running item cleanly.
            try
            {
                await transcriptionQueue.StopAsync();
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Stopping the transcription queue failed");
            }
        }

        await StopInputMonitorAsync();
        if (CurrentState is RecordingState.Preparing or RecordingState.Recording or RecordingState.Stopping)
        {
            try
            {
                await recordingService.StopAsync();
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Could not finalize recording during application shutdown");
            }
        }

        if (restoreBounds.Width >= 1 && restoreBounds.Height >= 1 &&
            !double.IsNaN(restoreBounds.Left) && !double.IsNaN(restoreBounds.Top))
        {
            settings.WindowWidth = restoreBounds.Width;
            settings.WindowHeight = restoreBounds.Height;
            settings.WindowLeft = restoreBounds.Left;
            settings.WindowTop = restoreBounds.Top;
        }

        settings.WindowMaximized = maximized;
        PopulateSettingsFromState();
        await settingsStore.SaveAsync(settings);

        // The Settings model manager may have left an uninstalled model selected (a default the owner has not
        // downloaded yet, or one just removed). The saved default above is untouched; this only makes sure the
        // recording card, which lists installed models, has a usable one selected.
        Transcription.EnsureInstalledSelection();
    }

    private void RestoreWindowPlacement()
    {
        if (settings.WindowLeft is not { } left || settings.WindowTop is not { } top)
        {
            return;
        }

        var virtualScreen = new Rect(
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight);
        var candidate = new Rect(left, top, WindowWidth, WindowHeight);
        candidate.Intersect(virtualScreen);

        // Only restore a saved position that still leaves a usable chunk of the window on a connected
        // monitor, so a since-disconnected display can never strand the window offscreen.
        if (candidate.Width >= 200 && candidate.Height >= 150)
        {
            WindowLeft = left;
            WindowTop = top;
        }

        WindowState = settings.WindowMaximized ? WindowState.Maximized : WindowState.Normal;
    }

    private void RefreshAccelerationStatus()
    {
        var capabilities = accelerationManager.Probe();
        activeBackend = capabilities.SelectedBackend;
        OnPropertyChanged(nameof(AccelerationChipText));

        IsCudaPackInstalled = accelerationPackManager.IsInstalled;
        if (!IsCudaPackBusy)
        {
            CudaPackStatusText = IsCudaPackInstalled
                ? capabilities.CudaToolkitAvailable
                    ? $"CUDA {accelerationPackManager.PackVersion} pack installed."
                    : $"CUDA {accelerationPackManager.PackVersion} pack installed, but CUDA Toolkit 13.0.1+ is not detected — using Vulkan."
                : "Optional. Adds an NVIDIA CUDA 13 backend; needs the CUDA Toolkit 13.0.1+ installed to take effect.";
        }

        OnPropertyChanged(nameof(CanDownloadCudaPack));
        OnPropertyChanged(nameof(CanRemoveCudaPack));

        if (!capabilities.CudaToolkitAvailable && SelectedComputeBackend == ComputeBackend.Auto)
        {
            AccelerationStatusText = "CUDA Toolkit 13.0.1+ not detected — using Vulkan when available.";
            return;
        }

        if (!capabilities.CudaToolkitAvailable && SelectedComputeBackend == ComputeBackend.Cuda)
        {
            AccelerationStatusText = "CUDA Toolkit 13.0.1+ not detected — forced CUDA will fall back to CPU after restart.";
            return;
        }

        var loaded = capabilities.RuntimeInfo == "Whisper runtime has not loaded yet."
            ? "Runtime loads when transcription starts."
            : capabilities.RuntimeInfo;
        AccelerationStatusText = $"Vulkan loader: {(capabilities.VulkanAvailable ? capabilities.VulkanLoaderVersion ?? "detected" : "not detected")}. {loaded}";
    }

    private void PopulateSettingsFromState()
    {
        settings.SelectedMicrophoneDeviceId = SelectedMicrophone?.IsNone == true ? null : SelectedMicrophone?.Id;
        settings.SelectedMicrophoneFriendlyName = SelectedMicrophone?.FriendlyName;
        settings.ComputerAudioMode = ComputerAudioMode;
        settings.SelectedOutputDeviceId = SelectedOutputDevice?.Id;
        settings.SelectedOutputFriendlyName = SelectedOutputDevice?.FriendlyName;
        settings.RememberedProcessName = SelectedApplication?.ProcessName;
        settings.TranscriptionModel = (Transcription.DefaultModel ?? Transcription.SelectedModel?.Model)?.ToString() ?? settings.TranscriptionModel;
        settings.TranscriptionLanguage = Transcription.SelectedLanguage;
        settings.LibrarySortOrder = LibrarySortOrder;
        settings.DefaultExportFormat = Transcription.SelectedExportFormat.ToString();
        settings.AutomaticallyTranscribeAfterRecording = AutoTranscribeAfterRecording;
        settings.RecoverInterruptedRecordingsOnStartup = RecoverInterruptedRecordings;
        settings.CompressOldRecordings = CompressOldRecordings;
        settings.CompressAfterDays = RecordingCompressionPolicy.ClampDays(CompressAfterDays);
        settings.ComputeBackend = SelectedComputeBackend.ToString();
        settings.GpuDeviceIndex = Math.Max(0, Transcription.GpuDeviceIndex);
        settings.TranscriptionThreadCount = Math.Max(0, Transcription.ThreadCount);
        settings.UseFlashAttention = Transcription.UseFlashAttention;
        settings.IdentifySpeakers = Transcription.IdentifySpeakers;
        settings.ExpectedSpeakerCount = Math.Max(0, Transcription.ExpectedSpeakerCount);
        settings.SpeakerMatchThreshold = Math.Clamp(Transcription.SpeakerMatchThreshold, 0.3, 0.9);
        settings.Theme = ThemeSetting;
        settings.TranscriptViewMode = Transcription.IsSpeakerView ? "Speakers" : "Segments";
        settings.TranscriptFontSize = Math.Clamp(Transcription.TranscriptFontSize, 12, 24);
        settings.ShowTranscriptTimestamps = Transcription.ShowTimestamps;
        settings.IncludePrereleaseUpdates = IncludePrereleaseUpdates;
        settings.CheckForUpdatesOnStartup = CheckForUpdatesOnStartup;
        settings.HotkeyRecordGesture = RecordHotkey.Gesture.Format();
        settings.HotkeyRecordEnabled = RecordHotkey.IsEnabled;
        settings.HotkeyMarkerGesture = MarkerHotkey.Gesture.Format();
        settings.HotkeyMarkerEnabled = MarkerHotkey.IsEnabled;
    }

    [RelayCommand]
    private async Task RefreshDevicesAsync()
    {
        if (!IsSourceSelectionEnabled)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await RefreshDevicesCoreAsync(usePersistedSelection: false);
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Audio devices could not be refreshed: {exception.Message}";
            logger.LogError(exception, "Audio device refresh failed");
        }
        finally
        {
            IsBusy = false;
            NotifyDerivedProperties();
        }
    }

    [RelayCommand]
    private async Task RefreshApplicationsAsync()
    {
        if (!IsSourceSelectionEnabled)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await RefreshApplicationsCoreAsync();
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Applications could not be refreshed: {exception.Message}";
            logger.LogError(exception, "Application refresh failed");
        }
        finally
        {
            IsBusy = false;
            NotifyDerivedProperties();
        }
    }

    [RelayCommand]
    private async Task StartRecordingAsync()
    {
        if (!CanRecord || SelectedMicrophone is null)
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        CurrentRecording = null;
        try
        {
            // Recording wins over queued transcription: the queue pauses, and the item it is running is
            // stopped (its stored transcript is untouched) and goes back to the front. Awaited, so no
            // Whisper run is left when capture starts; the queue resumes once the recording is finalized.
            await PauseQueueForRecordingAsync();

            if (CurrentState == RecordingState.Error)
            {
                recordingService.Reset();
            }

            // The idle meters hold the microphone (and the loopback endpoints) open. They are stopped and
            // awaited here, before the recording service opens any capture of its own, so a recording
            // never races a meter for a device.
            await StopInputMonitorAsync();

            var request = new RecordingRequest(SelectedMicrophone, ComputerAudioMode, SelectedOutputDevice, SelectedApplication);
            userStopRequested = false;
            await recordingService.StartAsync(request);
            RefreshLiveValues();
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
            logger.LogError(exception, "Recording command failed");
        }
        finally
        {
            IsBusy = false;
            RefreshLiveValues();

            // Only after the real state is known: a started recording leaves the setup view, so the
            // policy keeps the monitor off; a failed start returns to setup and the meters resume.
            monitorSuspended = false;
            RefreshInputMonitor();

            // A start that failed leaves nothing recording: the queue carries on. A running capture keeps it paused.
            ResumeQueueAfterRecording();
        }
    }

    [RelayCommand]
    private async Task StopRecordingAsync()
    {
        if (CurrentState is not (RecordingState.Preparing or RecordingState.Recording))
        {
            return;
        }

        userStopRequested = true;
        IsBusy = true;
        try
        {
            var recording = await recordingService.StopAsync();
            if (recording is not null)
            {
                await FinishStoppedRecordingAsync(recording);
            }
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
            logger.LogError(exception, "Stop command failed");
        }
        finally
        {
            IsBusy = false;
            RefreshLiveValues();

            // Finalized (Completed or Error) and the finished recording opened: the queue resumes.
            ResumeQueueAfterRecording();
        }
    }

    private async Task FinishStoppedRecordingAsync(RecordingCatalogItem recording)
    {
        await OpenRecordingAsync(recording);
        await RefreshHistoryAsync();

        // Post-stop only, and CanTranscribe already requires an installed model, so this never
        // triggers a download and never loads Whisper during capture.
        if (AutoTranscribeAfterRecording && Transcription.CanTranscribe)
        {
            await Transcription.TranscribeCommand.ExecuteAsync(null);
        }
    }

    /// <summary>
    /// The recording ended without the user pressing Stop (every source was dead for five minutes), so
    /// nothing is waiting on the stop command to open the finished recording. Called from the UI timer;
    /// it never lets an exception escape, so starting it without awaiting is safe.
    /// </summary>
    private async Task HandleAutoStoppedRecordingAsync()
    {
        handlingAutoStop = true;
        IsBusy = true;
        try
        {
            var recording = recordingService.LastRecording;
            if (recording is not null)
            {
                await FinishStoppedRecordingAsync(recording);
            }
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
            logger.LogError(exception, "Opening the automatically stopped recording failed");
        }
        finally
        {
            IsBusy = false;
            handlingAutoStop = false;
            RefreshLiveValues();
            ResumeQueueAfterRecording();
        }
    }

    [RelayCommand]
    private async Task SelectRecordingAsync(RecordingListItemViewModel? item)
    {
        if (item is null || IsRecordingVisible || IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await OpenRecordingAsync(item.Item);
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Recording could not be opened: {exception.Message}";
            logger.LogError(exception, "Failed to open recording {RecordingId}", item.Item.Metadata.Id);
        }
        finally
        {
            IsBusy = false;
            NotifyDerivedProperties();
        }
    }

    [RelayCommand]
    private void PlayPause()
    {
        if (playbackService.IsPlaying)
        {
            playbackService.Pause();
        }
        else
        {
            playbackService.Play();
        }

        OnPropertyChanged(nameof(PlayPauseLabel));
        OnPropertyChanged(nameof(IsPlaybackPlaying));
    }

    /// <summary>The transcript playback bar's speed button label: "1.0×", "1.25×", "1.5×", "2.0×" or "0.75×".</summary>
    public string PlaybackRateLabel => PlaybackRates.Label(playbackService.PlaybackRate);

    /// <summary>
    /// Cycles the playback speed 1.0 → 1.25 → 1.5 → 2.0 → 0.75 → 1.0. The rate lives in the playback
    /// service for the app session only (never persisted), so it resets to 1.0× on the next launch.
    /// </summary>
    [RelayCommand]
    private void CyclePlaybackRate()
    {
        playbackService.PlaybackRate = PlaybackRates.Next(playbackService.PlaybackRate);
        OnPropertyChanged(nameof(PlaybackRateLabel));
    }

    [RelayCommand]
    private void StopPlayback()
    {
        playbackService.Stop();
        Transcription.NotifyPlaybackStopped();
        RefreshPlaybackValues();
    }

    /// <summary>Moves the play position back 15 seconds (to the start at the earliest).</summary>
    [RelayCommand]
    private void SkipBack() => SeekRelative(-SkipInterval);

    /// <summary>Moves the play position forward 15 seconds (to the end at the latest).</summary>
    [RelayCommand]
    private void SkipForward() => SeekRelative(SkipInterval);

    private void SeekRelative(TimeSpan offset)
    {
        if (CurrentRecording is null)
        {
            return;
        }

        var target = playbackService.Position + offset;
        var end = playbackService.Duration;
        playbackService.Seek(target < TimeSpan.Zero ? TimeSpan.Zero : target > end ? end : target);
        RefreshPlaybackValues();
    }

    /// <summary>Starts renaming the open recording in place; Enter or focus loss commits, Esc cancels.</summary>
    [RelayCommand]
    private void BeginRename()
    {
        if (CurrentRecording is null || IsBusy)
        {
            return;
        }

        RecordingName = CurrentRecording.DisplayName;
        IsRenamingRecording = true;
    }

    [RelayCommand]
    private async Task CommitRenameAsync()
    {
        // Enter commits and then the box collapses and loses focus, which commits again: ignore the echo.
        if (!IsRenamingRecording)
        {
            return;
        }

        IsRenamingRecording = false;
        if (CanRenameRecording)
        {
            await RenameRecordingAsync();
        }
        else if (CurrentRecording is not null)
        {
            RecordingName = CurrentRecording.DisplayName;
        }
    }

    [RelayCommand]
    private void CancelRename()
    {
        if (!IsRenamingRecording)
        {
            return;
        }

        IsRenamingRecording = false;
        if (CurrentRecording is not null)
        {
            RecordingName = CurrentRecording.DisplayName;
        }
    }

    /// <summary>Exports the transcript in the chosen format (the "Export ▾" menu).</summary>
    [RelayCommand]
    private async Task ExportTranscriptAsAsync(TranscriptExportFormat format)
    {
        if (!Transcription.HasTranscript)
        {
            return;
        }

        Transcription.SelectedExportFormat = format;
        await Transcription.ExportTranscriptCommand.ExecuteAsync(null);
    }

    /// <summary>Opens Settings on the Models section (the transcription card's "Download in Settings" link).</summary>
    [RelayCommand]
    private void OpenModelSettings()
    {
        SettingsSection = SettingsSection.Models;
        ShowSettings();
    }

    /// <summary>Turns the "+ Add a tag" chip into the editable tag combo.</summary>
    [RelayCommand]
    private void BeginAddTag()
    {
        if (!CanEditTags)
        {
            return;
        }

        NewTagText = string.Empty;
        IsAddingTag = true;
    }

    /// <summary>Adds the typed tag (Enter) and closes the combo.</summary>
    [RelayCommand]
    private async Task CommitNewTagAsync()
    {
        await AddTagAsync();
        IsAddingTag = false;
    }

    /// <summary>Closes the combo without adding anything (Esc or focus loss).</summary>
    [RelayCommand]
    private void CancelAddTag()
    {
        IsAddingTag = false;
        NewTagText = string.Empty;
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (CurrentRecording is null)
        {
            return;
        }

        dialogService.RevealFile(CurrentRecording.MixPath);
    }

    [RelayCommand]
    private void ShowSettings()
    {
        if (IsBusy)
        {
            return;
        }

        Transcription.RefreshModelsForSettings();
        IsSettingsVisible = true;
    }

    [RelayCommand]
    private async Task CloseSettingsAsync()
    {
        IsSettingsVisible = false;
        PopulateSettingsFromState();
        await settingsStore.SaveAsync(settings);
    }

    [RelayCommand]
    private void ShowRecordingTab() => IsTranscriptTabSelected = false;

    [RelayCommand]
    private void ShowTranscriptTab()
    {
        if (CurrentRecording is not null)
        {
            IsTranscriptTabSelected = true;
        }
    }

    public void SetUpdateToken(string token) => pendingUpdateToken = token;

    public async Task SaveUpdateTokenAsync()
    {
        if (string.IsNullOrWhiteSpace(pendingUpdateToken))
        {
            UpdateStatusText = "Enter a GitHub token before saving, or leave the field empty to check without one.";
            return;
        }

        try
        {
            await updateCredentialStore.SaveAsync(pendingUpdateToken);
            pendingUpdateToken = null;
            HasSavedUpdateToken = true;
            UpdateStatusText = "Optional GitHub token saved securely for this Windows user.";
        }
        catch (Exception exception)
        {
            UpdateStatusText = $"Could not save the GitHub update token: {exception.Message}";
            logger.LogError(exception, "Could not save the DPAPI-protected update credential");
        }
    }

    public async Task ClearUpdateTokenAsync()
    {
        try
        {
            await updateCredentialStore.ClearAsync();
            pendingUpdateToken = null;
            availableUpdate = null;
            HasSavedUpdateToken = false;
            UpdateStatusText = "GitHub update token cleared. Updates are now checked without a token.";
            OnPropertyChanged(nameof(CanDownloadAndInstallUpdate));
        }
        catch (Exception exception)
        {
            UpdateStatusText = $"Could not clear the GitHub update token: {exception.Message}";
            logger.LogError(exception, "Could not clear the DPAPI-protected update credential");
        }
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        var token = await updateCredentialStore.LoadAsync();
        HasSavedUpdateToken = token is not null;
        await CheckForUpdatesCoreAsync(token);
    }

    private async Task CheckForUpdatesCoreAsync(string? token)
    {
        if (IsUpdateBusy)
        {
            return;
        }

        IsUpdateBusy = true;
        IsUpdateProgressIndeterminate = true;
        UpdateStatusText = "Checking GitHub Releases…";
        availableUpdate = null;
        OnPropertyChanged(nameof(CanDownloadAndInstallUpdate));
        try
        {
            // Bound the check independently of HttpClient.Timeout: with ResponseHeadersRead the body
            // read is not covered by it, so a stalled connection could otherwise hang here.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var result = await updateService.CheckAsync(token, IncludePrereleaseUpdates, timeout.Token);
            availableUpdate = result.Release;
            UpdateStatusText = result.Message;
        }
        catch (OperationCanceledException)
        {
            UpdateStatusText = "Update check timed out. Check your connection and try again.";
        }
        catch (Exception exception)
        {
            UpdateStatusText = $"Update check failed: {exception.Message}";
            logger.LogError(exception, "GitHub update check failed (token used: {TokenUsed})", token is not null);
        }
        finally
        {
            IsUpdateBusy = false;
            IsUpdateProgressIndeterminate = false;
            OnPropertyChanged(nameof(CanDownloadAndInstallUpdate));
        }
    }

    [RelayCommand]
    private async Task DownloadAndInstallUpdateAsync()
    {
        if (!CanDownloadAndInstallUpdate || availableUpdate is null)
        {
            return;
        }

        var token = await updateCredentialStore.LoadAsync();
        HasSavedUpdateToken = token is not null;

        var release = availableUpdate;
        updateOperation = new CancellationTokenSource();
        IsUpdateBusy = true;
        IsUpdateProgressIndeterminate = true;
        UpdateProgress = 0;
        UpdateStatusText = $"Downloading WhisperDesk {release.DisplayVersion}…";
        try
        {
            var progress = new Progress<ModelDownloadProgress>(value =>
            {
                IsUpdateProgressIndeterminate = value.Fraction is null;
                UpdateProgress = value.Fraction ?? 0;
                UpdateStatusText = value.TotalBytes is > 0
                    ? $"Downloading WhisperDesk {release.DisplayVersion} · {value.Fraction:P0}"
                    : $"Downloading WhisperDesk {release.DisplayVersion} · {value.BytesReceived / (1024d * 1024):0.0} MB";
            });
            var installer = await updateService.DownloadAsync(release, token, progress, updateOperation.Token);
            UpdateStatusText = "Installer verified. WhisperDesk will close and reopen to finish the update…";
            updateService.LaunchInstaller(installer);
            // The updater really exits: the window must not hide to the tray while Shutdown closes it.
            appLifetime.MarkExiting();
            Application.Current?.Shutdown();
        }
        catch (OperationCanceledException)
        {
            UpdateStatusText = "Update download canceled.";
        }
        catch (Exception exception)
        {
            UpdateStatusText = $"Update installation failed: {exception.Message}";
            logger.LogError(exception, "WhisperDesk update download or installer handoff failed");
        }
        finally
        {
            updateOperation.Dispose();
            updateOperation = null;
            IsUpdateBusy = false;
            IsUpdateProgressIndeterminate = false;
            OnPropertyChanged(nameof(CanDownloadAndInstallUpdate));
        }
    }

    [RelayCommand]
    private void CancelUpdateDownload() => updateOperation?.Cancel();

    [RelayCommand]
    private async Task DownloadCudaPackAsync()
    {
        if (!CanDownloadCudaPack)
        {
            return;
        }

        cudaPackOperation = new CancellationTokenSource();
        IsCudaPackBusy = true;
        IsCudaPackProgressIndeterminate = true;
        CudaPackProgress = 0;
        CudaPackStatusText = "Downloading the CUDA runtime pack…";
        OnPropertyChanged(nameof(CanDownloadCudaPack));
        OnPropertyChanged(nameof(CanRemoveCudaPack));

        try
        {
            var progress = new Progress<ModelDownloadProgress>(value =>
            {
                IsCudaPackProgressIndeterminate = value.Fraction is null;
                CudaPackProgress = value.Fraction ?? 0;
                CudaPackStatusText = value.TotalBytes is > 0
                    ? $"Downloading the CUDA runtime pack · {value.Fraction:P0}"
                    : $"Downloading the CUDA runtime pack · {value.BytesReceived / (1024d * 1024):0.0} MB";
            });
            await accelerationPackManager.DownloadAsync(progress, cudaPackOperation.Token);
            CudaPackStatusText = "CUDA runtime pack installed. Restart WhisperDesk and select the CUDA backend to use it.";
        }
        catch (OperationCanceledException)
        {
            CudaPackStatusText = "CUDA runtime pack download canceled.";
        }
        catch (Exception exception)
        {
            CudaPackStatusText = $"CUDA runtime pack download failed: {exception.Message}";
            logger.LogError(exception, "CUDA acceleration pack download failed");
        }
        finally
        {
            cudaPackOperation.Dispose();
            cudaPackOperation = null;
            IsCudaPackBusy = false;
            IsCudaPackProgressIndeterminate = false;
            RefreshAccelerationStatus();
        }
    }

    [RelayCommand]
    private async Task RemoveCudaPackAsync()
    {
        if (!CanRemoveCudaPack)
        {
            return;
        }

        IsCudaPackBusy = true;
        OnPropertyChanged(nameof(CanDownloadCudaPack));
        OnPropertyChanged(nameof(CanRemoveCudaPack));
        try
        {
            await accelerationPackManager.DeleteAsync();
            CudaPackStatusText = "CUDA runtime pack removed. Restart WhisperDesk to fall back to Vulkan or CPU.";
        }
        catch (Exception exception)
        {
            CudaPackStatusText = $"Could not remove the CUDA runtime pack: {exception.Message}";
            logger.LogError(exception, "CUDA acceleration pack removal failed");
        }
        finally
        {
            IsCudaPackBusy = false;
            RefreshAccelerationStatus();
        }
    }

    [RelayCommand]
    private void CancelCudaPackDownload() => cudaPackOperation?.Cancel();

    [RelayCommand]
    private void OpenRecordingsFolder() => dialogService.OpenFolder(RecordingsPath);

    [RelayCommand]
    private void OpenModelsFolder() => dialogService.OpenFolder(ModelsPath);

    [RelayCommand]
    private void OpenLogsFolder() => dialogService.OpenFolder(LogsPath);

    [RelayCommand]
    private void CopyDiagnostics()
    {
        var lines = new[]
        {
            $"WhisperDesk {AppVersion}",
            $"OS: {OperatingSystemText}",
            $"Architecture: {ArchitectureText}",
            $"Recordings: {RecordingsPath}",
            $"Models: {ModelsPath}",
            $"Logs: {LogsPath}",
            $"Recordings in library: {allRecordings.Count.ToString(CultureInfo.InvariantCulture)}",
            $"Distinct tags: {TagFilters.Count.ToString(CultureInfo.InvariantCulture)}",
            $"Indexed transcripts: {recordingItemsById.Values.Count(item => item.HasTranscriptStatus).ToString(CultureInfo.InvariantCulture)}",
        };
        try
        {
            clipboardService.SetText(string.Join(Environment.NewLine, lines));
            StatusMessage = "Diagnostics copied to the clipboard.";
        }
        catch (Exception exception)
        {
            StatusMessage = exception.Message;
            logger.LogWarning(exception, "Copying diagnostics to the clipboard failed");
        }
    }

    [RelayCommand]
    private void NewRecording()
    {
        if (IsBusy)
        {
            return;
        }

        Transcription.CancelCommand.Execute(null);
        playbackService.Stop();
        CurrentRecording = null;
        RecordingName = string.Empty;
        recordingService.Reset();
        ErrorMessage = null;
        RefreshLiveValues();
    }

    [RelayCommand]
    private async Task RenameRecordingAsync()
    {
        if (!CanRenameRecording || CurrentRecording is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await recordingStorage.RenameAsync(CurrentRecording, RecordingName);
            RecordingName = CurrentRecording.DisplayName;
            OnPropertyChanged(nameof(CurrentRecording));
            await RefreshHistoryAsync();
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Recording could not be renamed: {exception.Message}";
            logger.LogError(exception, "Failed to rename recording {RecordingId}", CurrentRecording.Metadata.Id);
        }
        finally
        {
            IsBusy = false;
            NotifyDerivedProperties();
        }
    }

    [RelayCommand]
    private async Task AddTagAsync()
    {
        if (!CanEditTags || CurrentRecording is null)
        {
            return;
        }

        var candidate = NewTagText.Trim();
        if (candidate.Length == 0 ||
            CurrentRecordingTags.Any(tag => string.Equals(tag, candidate, StringComparison.OrdinalIgnoreCase)))
        {
            NewTagText = string.Empty;
            return;
        }

        var updated = RecordingTags.Normalize([.. CurrentRecordingTags, candidate]);

        IsBusy = true;
        try
        {
            await recordingStorage.SetTagsAsync(CurrentRecording, updated);
            NewTagText = string.Empty;

            // SetTagsAsync mutates CurrentRecording.Metadata.Tags in place (mirroring RenameAsync), so
            // it already reflects the new tags; reload the library the same way RenameRecordingAsync
            // does so the sidebar's tag filters/rows and KnownTags stay consistent, then resync the
            // ObservableCollection the tag editor is bound to.
            await RefreshHistoryAsync();
            ResyncCurrentRecordingTags();
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Tag could not be added: {exception.Message}";
            logger.LogError(exception, "Failed to add a tag to recording {RecordingId}", CurrentRecording.Metadata.Id);
        }
        finally
        {
            IsBusy = false;
            NotifyDerivedProperties();
        }
    }

    [RelayCommand]
    private async Task RemoveTagAsync(string? tag)
    {
        if (!CanEditTags || CurrentRecording is null || string.IsNullOrEmpty(tag))
        {
            return;
        }

        var updated = CurrentRecordingTags
            .Where(existing => !string.Equals(existing, tag, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        IsBusy = true;
        try
        {
            await recordingStorage.SetTagsAsync(CurrentRecording, updated);
            await RefreshHistoryAsync();
            ResyncCurrentRecordingTags();
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Tag could not be removed: {exception.Message}";
            logger.LogError(exception, "Failed to remove a tag from recording {RecordingId}", CurrentRecording.Metadata.Id);
        }
        finally
        {
            IsBusy = false;
            NotifyDerivedProperties();
        }
    }

    [RelayCommand]
    private void BeginRenameTag(TagManagerItemViewModel? item)
    {
        if (item is null || !CanManageTags)
        {
            return;
        }

        foreach (var other in ManagedTags)
        {
            other.IsEditing = false;
        }

        item.EditText = item.Name;
        item.IsEditing = true;
    }

    [RelayCommand]
    private void CancelRenameTag(TagManagerItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        item.IsEditing = false;
        item.EditText = item.Name;
    }

    /// <summary>Renames (or merges) a tag on every recording that carries it.</summary>
    [RelayCommand]
    private async Task CommitRenameTagAsync(TagManagerItemViewModel? item)
    {
        if (item is null || !item.IsEditing || !CanManageTags)
        {
            return;
        }

        var normalized = RecordingTags.Normalize([item.EditText]);
        if (normalized.Count == 0)
        {
            TagManagerMessage = "A tag name cannot be empty.";
            return;
        }

        var newName = normalized[0];
        if (string.Equals(newName, item.Name, StringComparison.Ordinal))
        {
            CancelRenameTag(item);
            return;
        }

        // Renaming onto a tag that already exists (ignoring case) merges into it and adopts its casing,
        // so the library never carries two spellings of one tag. A pure case change of this same tag
        // (Interview -> interview) is not a merge and keeps the casing the owner typed.
        var existing = ManagedTags.FirstOrDefault(other =>
            !ReferenceEquals(other, item) &&
            string.Equals(other.Name, newName, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            newName = existing.Name;
        }

        item.IsEditing = false;
        var oldName = item.Name;
        var wasSelected = TagFilters.Any(filter =>
            filter.IsSelected && string.Equals(filter.Name, oldName, StringComparison.OrdinalIgnoreCase));
        var (changed, failed) = await ApplyTagChangeAsync(
            oldName,
            tags => RecordingTags.Rename(tags, oldName, newName));

        if (wasSelected)
        {
            var renamed = TagFilters.FirstOrDefault(filter =>
                string.Equals(filter.Name, newName, StringComparison.OrdinalIgnoreCase));
            if (renamed is not null)
            {
                renamed.IsSelected = true;
            }
        }

        TagManagerMessage = TagChangeSummary($"Renamed '{oldName}' to '{newName}'", changed, failed);
    }

    /// <summary>Removes a tag from every recording that carries it, after confirmation.</summary>
    [RelayCommand]
    private async Task DeleteTagAsync(TagManagerItemViewModel? item)
    {
        if (item is null || !CanManageTags)
        {
            return;
        }

        if (!dialogService.ConfirmTagDelete(item.Name, item.Count))
        {
            return;
        }

        var name = item.Name;
        var (changed, failed) = await ApplyTagChangeAsync(name, tags => RecordingTags.Remove(tags, name));
        TagManagerMessage = TagChangeSummary($"Deleted '{name}'", changed, failed);
    }

    private static string TagChangeSummary(string action, int changed, int failed)
    {
        var recordings = changed == 1 ? "1 recording" : $"{changed.ToString(CultureInfo.InvariantCulture)} recordings";
        return failed == 0
            ? $"{action} on {recordings}."
            : $"{action} on {recordings}, but {failed.ToString(CultureInfo.InvariantCulture)} could not be saved. Try again.";
    }

    /// <summary>
    /// Applies <paramref name="transform"/> to the tags of every recording that carries
    /// <paramref name="tag"/>, saving each one. A recording that fails to save is logged (id only,
    /// never content) and skipped so the rest still change. Reloads the library afterwards so the
    /// sidebar chips, tag editor and filters all see the result.
    /// </summary>
    private async Task<(int Changed, int Failed)> ApplyTagChangeAsync(
        string tag,
        Func<IReadOnlyList<string>, IReadOnlyList<string>> transform)
    {
        var affected = allRecordings
            .Where(recording => RecordingTags.ContainsAny(recording.Metadata.Tags, [tag]))
            .ToArray();
        var changed = 0;
        var failed = 0;

        IsBusy = true;
        try
        {
            foreach (var recording in affected)
            {
                try
                {
                    await recordingStorage.SetTagsAsync(recording, transform(recording.Metadata.Tags));
                    changed++;
                }
                catch (Exception exception)
                {
                    failed++;
                    logger.LogError(exception, "Failed to update tags on recording {RecordingId}", recording.Metadata.Id);
                }
            }

            await RefreshHistoryAsync();

            // CurrentRecording is not guaranteed to be the instance the reload produced, so copy the
            // reloaded tags onto it before resyncing the editor's collection.
            if (CurrentRecording is not null)
            {
                var fresh = allRecordings.FirstOrDefault(recording =>
                    string.Equals(recording.Metadata.Id, CurrentRecording.Metadata.Id, StringComparison.Ordinal));
                if (fresh is not null)
                {
                    CurrentRecording.Metadata.Tags = [.. fresh.Metadata.Tags];
                }
            }

            ResyncCurrentRecordingTags();
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Tags could not be updated: {exception.Message}";
            logger.LogError(exception, "Failed to reload the library after a tag change");
        }
        finally
        {
            IsBusy = false;
            NotifyDerivedProperties();
        }

        if (failed > 0)
        {
            ErrorMessage = $"{failed.ToString(CultureInfo.InvariantCulture)} recording(s) could not be updated.";
        }

        return (changed, failed);
    }

    /// <summary>Chooses the library sort order from the sidebar's sort menu.</summary>
    [RelayCommand]
    private void SetSortOrder(RecordingSortOrder order) => LibrarySortOrder = order;

    [RelayCommand]
    private void ClearTagFilters()
    {
        foreach (var filter in TagFilters)
        {
            filter.IsSelected = false;
        }
    }

    private void ResyncCurrentRecordingTags()
    {
        CurrentRecordingTags.Clear();
        if (CurrentRecording is null)
        {
            return;
        }

        foreach (var tag in CurrentRecording.Metadata.Tags)
        {
            CurrentRecordingTags.Add(tag);
        }
    }

    [RelayCommand]
    private async Task DeleteRecordingAsync()
    {
        if (!CanDeleteRecording || CurrentRecording is null)
        {
            return;
        }

        if (!dialogService.ConfirmRecordingDelete(CurrentRecording.DisplayName))
        {
            return;
        }

        var recording = CurrentRecording;
        IsBusy = true;
        try
        {
            Transcription.CancelCommand.Execute(null);
            if (Transcription.TranscribeCommand.ExecutionTask is { IsCompleted: false } transcribeTask)
            {
                try
                {
                    await transcribeTask;
                }
                catch (Exception exception)
                {
                    logger.LogInformation(
                        exception,
                        "In-flight transcription for {RecordingId} ended while its recording was being deleted",
                        recording.Metadata.Id);
                }
            }

            await playbackService.CloseAsync();
            await recordingStorage.DeleteAsync(recording);
            waveformService?.Forget(recording.Metadata.Id);
            CurrentRecording = null;
            RecordingName = string.Empty;
            await Transcription.LoadRecordingAsync(null, GetPreferredTranscriptionModel(), settings.TranscriptionLanguage);
            await RefreshHistoryAsync();
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Recording could not be deleted: {exception.Message}";
            logger.LogError(exception, "Failed to delete recording {RecordingId}", recording.Metadata.Id);
        }
        finally
        {
            IsBusy = false;
            NotifyDerivedProperties();
        }
    }

    [RelayCommand]
    private async Task ImportRecordingAsync()
    {
        if (!CanImportRecording)
        {
            return;
        }

        var sourcePath = dialogService.ChooseAudioImport();
        if (sourcePath is null)
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var imported = await importService.ImportAsync(sourcePath);
            await OpenRecordingAsync(imported);
            await RefreshHistoryAsync();
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Audio could not be imported: {exception.Message}";
            logger.LogError(exception, "Failed to import audio from {SourcePath}", sourcePath);
        }
        finally
        {
            IsBusy = false;
            NotifyDerivedProperties();
        }
    }

    partial void OnComputerAudioModeChanged(ComputerAudioMode value)
    {
        _ = value;
        NotifyDerivedProperties();
    }

    partial void OnSelectedMicrophoneChanged(AudioDeviceInfo? value)
    {
        if (!refreshingDevices)
        {
            SelectionNotice = null;
        }

        OnPropertyChanged(nameof(CanToggleMicTest));
        ToggleMicTestCommand.NotifyCanExecuteChanged();
        if (value is not { IsNone: false, IsAvailable: true, Id: not null })
        {
            IsMicTestActive = false;
        }

        OnPropertyChanged(nameof(CanRecord));
        OnPropertyChanged(nameof(IsMicrophoneOn));
        OnPropertyChanged(nameof(MicrophoneChipText));
        RefreshInputMonitor();
    }

    partial void OnSelectedOutputDeviceChanged(AudioDeviceInfo? value)
    {
        _ = value;
        if (!refreshingDevices)
        {
            SelectionNotice = null;
        }

        OnPropertyChanged(nameof(CanRecord));
        RefreshInputMonitor();
    }

    partial void OnSelectedApplicationChanged(ProcessApplicationInfo? value)
    {
        _ = value;
        OnPropertyChanged(nameof(CanRecord));
        RefreshInputMonitor();
    }

    partial void OnWindowStateChanged(WindowState value)
    {
        _ = value;

        // A minimised window shows no meters, so nothing should keep a microphone open for them.
        RefreshInputMonitor();
    }

    /// <summary>
    /// Records that the window was hidden to, or brought back from, the notification area. A hidden
    /// window shows no meters, so the idle monitor stops and the microphone is released.
    /// </summary>
    public void SetHiddenToTray(bool hidden) => IsHiddenToTray = hidden;

    partial void OnIsHiddenToTrayChanged(bool value)
    {
        _ = value;
        RefreshInputMonitor();
    }

    partial void OnLibrarySearchStatusChanged(string value)
    {
        _ = value;
        OnPropertyChanged(nameof(LibraryStatusLine));
    }

    partial void OnCurrentStateChanged(RecordingState value)
    {
        Transcription.IsCaptureActive = IsCaptureActive;
        OnPropertyChanged(nameof(CanAddMarker));
        NotifyDerivedProperties();
        RefreshBatchProperties();

        // A recording that failed outright has no finish step to resume the queue; one that stopped
        // normally resumes it from the stop handlers, after the finished recording has been opened.
        if (value is RecordingState.Error or RecordingState.Idle)
        {
            ResumeQueueAfterRecording();
        }
    }

    partial void OnIsSettingsVisibleChanged(bool value)
    {
        _ = value;
        NotifyDerivedProperties();
    }

    partial void OnIsTranscriptTabSelectedChanged(bool value)
    {
        _ = value;
        NotifyDerivedProperties();
    }

    partial void OnSettingsSectionChanged(SettingsSection value)
    {
        _ = value;
        OnPropertyChanged(nameof(SettingsSectionTitle));
        OnPropertyChanged(nameof(SettingsSectionDescription));
        OnPropertyChanged(nameof(SettingsFooterNote));
        if (value == SettingsSection.Voices)
        {
            Voices.RefreshCommand.Execute(null);
        }
    }

    partial void OnSelectedComputeBackendChanged(ComputeBackend value)
    {
        _ = value;
        RefreshAccelerationStatus();
    }

    partial void OnIsCudaPackInstalledChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(CanDownloadCudaPack));
        OnPropertyChanged(nameof(CanRemoveCudaPack));
    }

    partial void OnIsCudaPackBusyChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(CanDownloadCudaPack));
        OnPropertyChanged(nameof(CanRemoveCudaPack));
    }

    partial void OnIsUpdateBusyChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(CanCheckForUpdates));
        OnPropertyChanged(nameof(CanDownloadAndInstallUpdate));
    }

    partial void OnCurrentRecordingChanged(RecordingCatalogItem? value)
    {
        // OpenRecordingAsync populates CurrentRecordingTags itself right after assigning
        // CurrentRecording; every other assignment site sets it to null (new/start/delete), so
        // clearing here centrally keeps the tag editor from ever showing a stale recording's tags.
        if (value is null)
        {
            CurrentRecordingTags.Clear();

            // New recording / delete must return to the recorder, never leave a dangling transcript pane.
            IsTranscriptTabSelected = false;
            IsRenamingRecording = false;
            IsAddingTag = false;
            CancelWaveformLoad();
            WaveformPeaks = [];
            CompletedFilesLine = string.Empty;
        }

        ResyncMarkers();
        UpdateCurrentRowFlags();
        RefreshQueueContext();
        NotifyDerivedProperties();
        OnPropertyChanged(nameof(CompletedDurationText));
        OnPropertyChanged(nameof(CanEditTags));
        OnPropertyChanged(nameof(CanManageTags));
    }

    /// <summary>Marks the library row of the open recording, so the list raises it.</summary>
    private void UpdateCurrentRowFlags()
    {
        var currentId = CurrentRecording?.Metadata.Id;
        foreach (var (id, item) in recordingItemsById)
        {
            item.IsCurrent = currentId is not null && string.Equals(id, currentId, StringComparison.Ordinal);
        }
    }

    partial void OnPlaybackPositionSecondsChanged(double value)
    {
        if (!updatingPlaybackPosition)
        {
            playbackService.Seek(TimeSpan.FromSeconds(value));
        }

        OnPropertyChanged(nameof(PlaybackPositionText));
        OnPropertyChanged(nameof(PlaybackClockText));
    }

    partial void OnLibrarySearchTextChanged(string value)
    {
        // Name matching is instant and in-memory, so apply it immediately; the transcript half of
        // the search is debounced and tracked separately via LibrarySearchCompletion.
        ApplyLibraryFilter();
        LibrarySearchCompletion = SearchTranscriptsAsync(value);
    }

    partial void OnThemeSettingChanged(string value) => themeService?.Apply(value);

    partial void OnLibrarySortOrderChanged(RecordingSortOrder value)
    {
        _ = value;
        OnPropertyChanged(nameof(SortOrderLabel));
        ApplyLibraryFilter();
    }

    partial void OnRecordingNameChanged(string value)
    {
        _ = value;
        OnPropertyChanged(nameof(CanRenameRecording));
    }

    partial void OnIsBusyChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(CanRenameRecording));
        OnPropertyChanged(nameof(CanDeleteRecording));
        OnPropertyChanged(nameof(CanImportRecording));
        OnPropertyChanged(nameof(IsLibraryActionEnabled));
        OnPropertyChanged(nameof(CanEditTags));
        OnPropertyChanged(nameof(CanManageTags));
    }

    private void OnTranscriptionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TranscriptionViewModel.GpuDeviceIndex))
        {
            OnPropertyChanged(nameof(AccelerationChipText));
            return;
        }

        if (e.PropertyName == nameof(TranscriptionViewModel.IsBusy))
        {
            // Deleting the open recording must not race an in-flight transcription's file access.
            OnPropertyChanged(nameof(CanDeleteRecording));
            OnPropertyChanged(nameof(CanRecord));

            // A transcription of the user's own that just ended may have been holding the queue back.
            transcriptionQueue?.Kick();
            return;
        }

        if (e.PropertyName is nameof(TranscriptionViewModel.IsTranscribing)
            or nameof(TranscriptionViewModel.ProgressValue)
            or nameof(TranscriptionViewModel.IsProgressIndeterminate))
        {
            UpdateTranscribingRow();
            return;
        }

        if (e.PropertyName == nameof(TranscriptionViewModel.Transcript))
        {
            // The header's speaker count and the footer's file list both follow the transcript.
            OnPropertyChanged(nameof(CompletedMetaLine));
            OnPropertyChanged(nameof(TranscriptMetaLine));
            RefreshCompletedFiles();
        }

        if (e.PropertyName != nameof(TranscriptionViewModel.Transcript) || CurrentRecording is null)
        {
            return;
        }

        // Safe as a targeted, in-place patch (unlike rename/delete/import, which reload the whole
        // library): this only touches a display-only field on the row already resolved by Metadata.Id,
        // so it doesn't depend on CurrentRecording and the library row being the same object instance.
        if (recordingItemsById.TryGetValue(CurrentRecording.Metadata.Id, out var item))
        {
            item.TranscriptStatus = Transcription.Transcript?.Status;
        }

        // A freshly generated transcript is searchable without a restart. Assigning the returned
        // Task straight into LibrarySearchCompletion happens synchronously here (calling an async
        // method returns its Task immediately, before any of its own awaits run), so a caller that
        // reads LibrarySearchCompletion right after this event fires observes the new pipeline, not
        // a stale already-completed one.
        LibrarySearchCompletion = ReindexCurrentRecordingAsync(CurrentRecording);
    }

    /// <summary>
    /// Mirrors the running transcription onto the open recording's library row ("Transcribing 62%"), and
    /// clears the row again when it ends.
    /// </summary>
    private void UpdateTranscribingRow()
    {
        if (Transcription.IsTranscribing)
        {
            transcribingRecordingId ??= CurrentRecording?.Metadata.Id;
        }

        var activeId = Transcription.IsTranscribing ? transcribingRecordingId : null;
        if (activeId is null)
        {
            transcribingRecordingId = null;
        }

        ApplyTranscribingRows();
    }

    private void OnTranscriptSaved(object? sender, EventArgs e)
    {
        _ = sender;
        _ = e;
        if (CurrentRecording is not null)
        {
            LibrarySearchCompletion = ReindexCurrentRecordingAsync(CurrentRecording);
        }
    }

    private void OnTranscriptionCompleted(object? sender, EventArgs e)
    {
        _ = sender;
        _ = e;
        if (CurrentRecording is not null)
        {
            IsTranscriptTabSelected = true;
        }
    }

    /// <summary>
    /// Refreshes the transcript search index for a single recording (after transcription completes
    /// or an edit is saved) and, if a library search is active, re-runs it so the sidebar reflects
    /// the new text immediately. Exceptions are logged rather than thrown so this can safely be
    /// fired without being awaited by its caller.
    /// </summary>
    private async Task ReindexCurrentRecordingAsync(RecordingCatalogItem recording)
    {
        try
        {
            await searchIndex.RefreshRecordingAsync(recording);
            if (!string.IsNullOrWhiteSpace(LibrarySearchText))
            {
                await RunTranscriptSearchAndApplyAsync(LibrarySearchText.Trim(), CancellationToken.None);
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Re-indexing the transcript for {RecordingId} failed", recording.Metadata.Id);
        }
    }

    private async Task RefreshDevicesCoreAsync(bool usePersistedSelection)
    {
        var previousMicrophoneId = usePersistedSelection ? settings.SelectedMicrophoneDeviceId : SelectedMicrophone?.Id;
        var previousMicrophoneName = usePersistedSelection ? settings.SelectedMicrophoneFriendlyName : SelectedMicrophone?.FriendlyName;
        var previousOutputId = usePersistedSelection ? settings.SelectedOutputDeviceId : SelectedOutputDevice?.Id;
        var previousOutputName = usePersistedSelection ? settings.SelectedOutputFriendlyName : SelectedOutputDevice?.FriendlyName;

        var microphoneDevices = await deviceService.GetMicrophonesAsync();
        var outputDevices = await deviceService.GetOutputDevicesAsync();
        var defaultMicrophoneId = await deviceService.GetDefaultMicrophoneIdAsync();

        DeviceSelectionResult microphoneResolution;
        DeviceSelectionResult outputResolution;
        refreshingDevices = true;
        try
        {
            Microphones.Clear();
            Microphones.Add(AudioDeviceInfo.None);
            foreach (var device in microphoneDevices)
            {
                Microphones.Add(device);
            }

            // A saved microphone that has gone is replaced by the Windows default (or the first real
            // one, or None) and that replacement becomes the new saved choice below.
            microphoneResolution = DeviceSelectionResolver.ResolveMicrophone(
                Microphones, previousMicrophoneId, previousMicrophoneName, defaultMicrophoneId);
            SelectedMicrophone = microphoneResolution.Selection;

            OutputDevices.Clear();
            foreach (var device in outputDevices)
            {
                OutputDevices.Add(device);
            }

            outputResolution = DeviceSelectionResolver.ResolveOutput(OutputDevices, previousOutputId, previousOutputName);
            SelectedOutputDevice = outputResolution.Selection;
        }
        finally
        {
            refreshingDevices = false;
        }

        SelectionNotice = microphoneResolution.Notice ?? outputResolution.Notice;

        // With no microphone at all the fallback is None for this session only: saving None would stop the
        // next real microphone from being picked up when one is connected.
        if (microphoneResolution.Notice is not null && !microphoneResolution.Selection.IsNone)
        {
            await PersistMicrophoneSelectionAsync();
        }
    }

    /// <summary>
    /// Saves just the microphone choice, right away, so an automatic fallback sticks even if the app is
    /// closed without ever visiting Settings. A failed save is logged and never blocks the refresh.
    /// </summary>
    private async Task PersistMicrophoneSelectionAsync()
    {
        try
        {
            settings.SelectedMicrophoneDeviceId = SelectedMicrophone?.IsNone == true ? null : SelectedMicrophone?.Id;
            settings.SelectedMicrophoneFriendlyName = SelectedMicrophone?.FriendlyName;
            await settingsStore.SaveAsync(settings);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The fallback microphone choice could not be saved");
        }
    }

    private async Task RefreshApplicationsCoreAsync()
    {
        var rememberedName = SelectedApplication?.ProcessName ?? settings.RememberedProcessName;
        var applications = await processService.GetApplicationsAsync();
        Applications.Clear();
        foreach (var application in applications)
        {
            Applications.Add(application);
        }

        SelectedApplication = Applications.FirstOrDefault(application =>
            string.Equals(application.ProcessName, rememberedName, StringComparison.OrdinalIgnoreCase));
    }

    private async Task RefreshHistoryAsync()
    {
        // Reloads the full library from disk after any single-recording mutation (rename/delete/import/
        // stop). RecordingCatalogItem/RecordingMetadata have no stable identity guarantee across the app
        // (CurrentRecording and a library row are not always the same object instance), so a full reload
        // is the one mechanism that keeps every view of a recording's data consistent, rather than trying
        // to patch rows in place.
        var history = await recordingStorage.GetHistoryAsync();
        allRecordings.Clear();
        allRecordings.AddRange(history);

        // Per-recording status reads are independent disk I/O; run them concurrently instead of one at a time.
        var statusResults = await Task.WhenAll(history.Select(async recording =>
            (Recording: recording, Status: await transcriptRepository.TryGetStatusAsync(recording.DirectoryPath))));

        recordingItemsById.Clear();
        foreach (var result in statusResults)
        {
            var item = new RecordingListItemViewModel(result.Recording)
            {
                TranscriptStatus = result.Status,
            };

            // The library reloads into brand-new row instances (see the identity note above), so any
            // transcript-search hit already found for this recording must be reapplied by id, or a
            // rename/delete/import elsewhere in the library would silently drop this row's snippet.
            if (transcriptHitsById.TryGetValue(result.Recording.Metadata.Id, out var hit))
            {
                item.SearchHit = hit;
            }

            if (string.Equals(result.Recording.Metadata.Id, transcribingRecordingId, StringComparison.Ordinal))
            {
                item.IsTranscribing = true;
                item.TranscribingFraction = Transcription.IsProgressIndeterminate ? null : Transcription.ProgressValue;
            }

            InitializeBatchRow(item);
            recordingItemsById[result.Recording.Metadata.Id] = item;
        }

        // Rows are rebuilt on every reload: carry the queue's Queued, Done and Failed marks over to them.
        ApplyTranscribingRows();
        UpdateCurrentRowFlags();
        RebuildTagFilters();
        RefreshKnownTags();

        // Started, not awaited: a rename/delete/import must not block on re-indexing every
        // recording's transcript. RefreshSearchIndexAsync never throws (it logs and swallows
        // internally), and callers that need to observe completion (InitializeAsync, a debounced
        // search, tests) await the stored searchIndexRefresh/LibrarySearchCompletion task instead.
        searchIndexRefresh = RefreshSearchIndexAsync(history);

        ApplyLibraryFilter();
    }

    private async Task RefreshSearchIndexAsync(IReadOnlyList<RecordingCatalogItem> history)
    {
        try
        {
            await searchIndex.RefreshAsync(history);
            if (!string.IsNullOrWhiteSpace(LibrarySearchText))
            {
                // Applies the search directly rather than through RunTranscriptSearchAndApplyAsync:
                // this method's own Task is what searchIndexRefresh holds while it runs, so waiting on
                // that field here would be waiting on itself and never complete. The refresh this
                // method just awaited above is already current, so there is nothing left to wait for.
                await ApplyTranscriptSearchAsync(LibrarySearchText.Trim(), CancellationToken.None);
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Refreshing the transcript search index failed");
        }
    }

    /// <summary>
    /// The debounced entry point for the transcript half of the library search, triggered by every
    /// <see cref="LibrarySearchText"/> keystroke. Cancels any in-flight search, waits 250 ms, waits
    /// for a pending index refresh if one is running, then searches and applies the results. A blank
    /// query clears any existing hits immediately with no delay.
    /// </summary>
    private async Task SearchTranscriptsAsync(string rawQuery)
    {
        librarySearchOperation?.Cancel();
        librarySearchOperation?.Dispose();
        var operation = new CancellationTokenSource();
        librarySearchOperation = operation;
        var token = operation.Token;

        var query = rawQuery.Trim();
        if (query.Length == 0)
        {
            ClearTranscriptHits();
            ApplyLibraryFilter();
            return;
        }

        try
        {
            await Task.Delay(250, token);
            await RunTranscriptSearchAndApplyAsync(query, token);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer keystroke; the newer search owns the outcome.
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Transcript search failed: {exception.Message}";
            logger.LogError(exception, "Transcript search failed");
        }
        finally
        {
            if (ReferenceEquals(librarySearchOperation, operation))
            {
                librarySearchOperation = null;
            }

            operation.Dispose();
        }
    }

    /// <summary>
    /// Waits for any in-flight index refresh (other than one this call is itself part of — see
    /// <see cref="RefreshSearchIndexAsync"/>), then runs and applies the search. Shared by the
    /// debounced keystroke path and the immediate re-index-after-change path (which passes
    /// <see cref="CancellationToken.None"/>).
    /// </summary>
    private async Task RunTranscriptSearchAndApplyAsync(string query, CancellationToken token)
    {
        if (searchIndexRefresh is { IsCompleted: false } pendingRefresh)
        {
            LibrarySearchStatus = "Indexing transcripts…";
            await pendingRefresh;
        }

        token.ThrowIfCancellationRequested();
        await ApplyTranscriptSearchAsync(query, token);
    }

    /// <summary>
    /// Runs the search on the thread pool over the current index snapshot and applies the results to
    /// every current row and the sidebar status text. No I/O and no dependency on
    /// <see cref="searchIndexRefresh"/>, so it is safe to call from within that very task.
    /// </summary>
    private async Task ApplyTranscriptSearchAsync(string query, CancellationToken token)
    {
        var hits = await Task.Run(() => searchIndex.Search(query), token);

        transcriptHitsById.Clear();
        foreach (var hit in hits)
        {
            transcriptHitsById[hit.RecordingId] = hit;
        }

        foreach (var (id, item) in recordingItemsById)
        {
            item.SearchHit = transcriptHitsById.TryGetValue(id, out var hit) ? hit : null;
        }

        LibrarySearchStatus = transcriptHitsById.Count switch
        {
            0 => string.Empty,
            1 => "1 recording matches in transcripts",
            var count => $"{count.ToString(CultureInfo.InvariantCulture)} recordings match in transcripts",
        };

        ApplyLibraryFilter();
    }

    private void ClearTranscriptHits()
    {
        if (transcriptHitsById.Count == 0 && LibrarySearchStatus.Length == 0)
        {
            return;
        }

        transcriptHitsById.Clear();
        foreach (var item in recordingItemsById.Values)
        {
            item.SearchHit = null;
        }

        LibrarySearchStatus = string.Empty;
    }

    private void RebuildTagFilters()
    {
        var previouslySelected = new HashSet<string>(
            TagFilters.Where(filter => filter.IsSelected).Select(filter => filter.Name),
            StringComparer.OrdinalIgnoreCase);

        foreach (var filter in TagFilters)
        {
            filter.SelectionChanged -= OnTagFilterSelectionChanged;
        }

        TagFilters.Clear();
        foreach (var (tag, count) in RecordingTags.Summarize(allRecordings))
        {
            var filter = new TagFilterViewModel(tag, count) { IsSelected = previouslySelected.Contains(tag) };
            filter.SelectionChanged += OnTagFilterSelectionChanged;
            TagFilters.Add(filter);
        }

        OnPropertyChanged(nameof(HasTagFilters));
        OnPropertyChanged(nameof(HasSelectedTagFilters));

        ManagedTags.Clear();
        foreach (var filter in TagFilters)
        {
            ManagedTags.Add(new TagManagerItemViewModel(filter.Name, filter.Count));
        }

        OnPropertyChanged(nameof(HasManagedTags));
        OnPropertyChanged(nameof(HasNoManagedTags));
    }

    private void OnTagFilterSelectionChanged(object? sender, EventArgs e)
    {
        _ = sender;
        _ = e;
        OnPropertyChanged(nameof(HasSelectedTagFilters));
        ApplyLibraryFilter();
    }

    private void RefreshKnownTags()
    {
        var tags = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var recording in allRecordings)
        {
            foreach (var tag in recording.Metadata.Tags)
            {
                if (!string.IsNullOrWhiteSpace(tag))
                {
                    tags.Add(tag);
                }
            }
        }

        foreach (var suggestion in RecordingTags.DefaultSuggestions)
        {
            tags.Add(suggestion);
        }

        KnownTags = tags.ToArray();
    }

    private void ApplyLibraryFilter()
    {
        var selectedTags = TagFilters.Where(filter => filter.IsSelected).Select(filter => filter.Name).ToArray();
        IReadOnlySet<string>? transcriptMatchIds = transcriptHitsById.Count > 0
            ? new HashSet<string>(transcriptHitsById.Keys, StringComparer.Ordinal)
            : null;
        var filtered = RecordingLibraryQuery.Apply(allRecordings, LibrarySearchText, LibrarySortOrder, selectedTags, transcriptMatchIds);
        var desired = new List<RecordingListItemViewModel>(filtered.Count);
        foreach (var recording in filtered)
        {
            if (recordingItemsById.TryGetValue(recording.Metadata.Id, out var item))
            {
                desired.Add(item);
            }
        }

        // Sync Recordings to `desired` with targeted Remove/Insert/Move instead of Clear+rebuild, so the
        // bound ListBox gets granular change notifications instead of one Reset per keystroke (which would
        // otherwise discard/regenerate every row's visuals and reset scroll position on every search edit).
        var desiredSet = new HashSet<RecordingListItemViewModel>(desired);
        for (var index = Recordings.Count - 1; index >= 0; index--)
        {
            if (!desiredSet.Contains(Recordings[index]))
            {
                Recordings.RemoveAt(index);
            }
        }

        for (var index = 0; index < desired.Count; index++)
        {
            var item = desired[index];
            var currentIndex = Recordings.IndexOf(item);
            if (currentIndex < 0)
            {
                Recordings.Insert(index, item);
            }
            else if (currentIndex != index)
            {
                Recordings.Move(currentIndex, index);
            }
        }

        OnPropertyChanged(nameof(LibraryStatusLine));
        RefreshBatchProperties();
    }

    /// <summary>
    /// A track may have been switched from WAV to FLAC on disk after this copy of the metadata was loaded
    /// (the change normally reaches it through <see cref="ApplyCompressedFileNames"/>); when the mix is not
    /// where this copy says, re-read the file names from <c>recording.json</c>.
    /// </summary>
    private async Task SyncFileNamesFromDiskAsync(RecordingCatalogItem recording)
    {
        var onDisk = await recordingStorage.TryLoadMetadataAsync(Path.Combine(recording.DirectoryPath, "recording.json"));
        if (onDisk is null)
        {
            return;
        }

        recording.Metadata.Microphone.File = onDisk.Microphone.File;
        recording.Metadata.ComputerAudio.File = onDisk.ComputerAudio.File;
        recording.Metadata.MixFile = onDisk.MixFile;
    }

    private async Task OpenRecordingAsync(RecordingCatalogItem recording)
    {
        if (!File.Exists(recording.MixPath))
        {
            await SyncFileNamesFromDiskAsync(recording);
        }

        if (!File.Exists(recording.MixPath))
        {
            throw new FileNotFoundException("The mixed playback file is missing.", recording.MixPath);
        }

        isScrubbingPlayback = false;
        await playbackService.OpenAsync(recording.MixPath);
        IsRenamingRecording = false;
        IsAddingTag = false;
        CurrentRecording = recording;
        StartWaveformLoad(recording);
        RecordingName = recording.DisplayName;
        CurrentRecordingTags.Clear();
        foreach (var tag in recording.Metadata.Tags)
        {
            CurrentRecordingTags.Add(tag);
        }

        var hadSearchHit = transcriptHitsById.ContainsKey(recording.Metadata.Id);
        await Transcription.LoadRecordingAsync(recording, GetPreferredTranscriptionModel(), settings.TranscriptionLanguage);
        Transcription.EnsureInstalledSelection();

        // Carry the query into the transcript view's existing highlight/Prev/Next/seek behavior, but
        // only when this row was actually opened because it matched by transcript text (not a
        // name-only match), matching what the sidebar snippet promised.
        if (hadSearchHit && !string.IsNullOrWhiteSpace(LibrarySearchText))
        {
            Transcription.SearchText = LibrarySearchText.Trim();
        }

        // A recording with a transcript opens straight onto its transcript; one without opens on the
        // details tab so the Transcribe controls are in front of the user.
        IsTranscriptTabSelected = Transcription.HasSegments;

        RefreshCompletedFiles();
        OnPropertyChanged(nameof(CompletedMetaLine));
        OnPropertyChanged(nameof(TranscriptMetaLine));
        RefreshPlaybackValues();
    }

    /// <summary>
    /// Scans the recording's mix in the background for the player's waveform. A newer selection cancels the
    /// scan in flight; the result is applied only if its recording is still the open one. Never throws.
    /// </summary>
    private void StartWaveformLoad(RecordingCatalogItem recording)
    {
        CancelWaveformLoad();
        WaveformPeaks = [];
        if (waveformService is null)
        {
            return;
        }

        var operation = new CancellationTokenSource();
        waveformOperation = operation;
        WaveformCompletion = LoadWaveformAsync(waveformService, recording.Metadata.Id, recording.MixPath, operation.Token);
    }

    private async Task LoadWaveformAsync(IWaveformService service, string recordingId, string path, CancellationToken cancellationToken)
    {
        try
        {
            var peaks = await service.GetPeaksAsync(recordingId, path, WaveformBucketCount, cancellationToken);
            if (!cancellationToken.IsCancellationRequested &&
                string.Equals(CurrentRecording?.Metadata.Id, recordingId, StringComparison.Ordinal))
            {
                WaveformPeaks = peaks;
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by another selection; nothing to show.
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not read the waveform of recording {RecordingId}", recordingId);
        }
    }

    private void CancelWaveformLoad()
    {
        waveformOperation?.Cancel();
        waveformOperation?.Dispose();
        waveformOperation = null;
    }

    /// <summary>Lists the files of the open recording that exist, for the sheet's footer strip.</summary>
    private void RefreshCompletedFiles()
    {
        if (CurrentRecording is not { } recording)
        {
            CompletedFilesLine = string.Empty;
            return;
        }

        var names = new List<string>(5);
        void AddIfPresent(string? fileName)
        {
            if (!string.IsNullOrWhiteSpace(fileName) &&
                !names.Contains(fileName, StringComparer.OrdinalIgnoreCase) &&
                File.Exists(Path.Combine(recording.DirectoryPath, fileName)))
            {
                names.Add(fileName);
            }
        }

        AddIfPresent(recording.Metadata.Microphone.File);
        AddIfPresent(recording.Metadata.ComputerAudio.File);
        AddIfPresent(recording.Metadata.ImportedAudio?.ManagedFile);
        AddIfPresent(Path.GetFileName(recording.MixPath));
        AddIfPresent("transcript.json");
        CompletedFilesLine = string.Join(" · ", names);
    }

    public void BeginPlaybackScrub() => isScrubbingPlayback = true;

    public void EndPlaybackScrub()
    {
        isScrubbingPlayback = false;
        playbackService.Seek(TimeSpan.FromSeconds(PlaybackPositionSeconds));
        RefreshPlaybackValues();
    }

    private TranscriptionModel GetPreferredTranscriptionModel() =>
        Enum.TryParse<TranscriptionModel>(settings.TranscriptionModel, ignoreCase: true, out var model)
            ? model
            : TranscriptionModel.SmallEn;

    /// <summary>
    /// Polls the recording service and refreshes everything the live views show. The UI timer calls this
    /// about 25 times a second; it is public so tests can drive it without a running dispatcher.
    /// </summary>
    public void RefreshLiveValues()
    {
        if (IsMicTestActive && timeProvider.GetElapsedTime(micTestStartedAt) >= MicTestDuration)
        {
            IsMicTestActive = false;
        }

        var progress = recordingService.Progress;
        var previousState = CurrentState;
        CurrentState = progress.State;
        if (previousState is RecordingState.Recording or RecordingState.Stopping &&
            progress.State == RecordingState.Completed &&
            !userStopRequested &&
            !handlingAutoStop)
        {
            _ = HandleAutoStoppedRecordingAsync();
        }

        ElapsedText = progress.Elapsed.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
        MarkerCount = progress.MarkerCount;
        MicrophoneLevel = progress.MicrophoneLevel;
        ComputerLevel = progress.ComputerLevel;
        MicrophoneStatus = SelectedMicrophone?.IsNone == true
            ? "Off"
            : progress.MicrophoneActive ? "Active" : IsRecordingVisible ? "Stopped" : "Ready";
        ComputerStatus = ComputerAudioMode == ComputerAudioMode.None
            ? "Off"
            : progress.ComputerActive ? "Active" : IsRecordingVisible ? "Stopped" : "Ready";
        StatusMessage = progress.Status;
        RecordingDestination = progress.Destination;
        var isRecording = progress.State == RecordingState.Recording;
        MicrophoneSource.Update(progress.MicrophoneDevice, isRecording);
        ComputerSource.Update(progress.ComputerDevice, isRecording);
        RecordingAlertText = isRecording
            ? RecordingAlerts.Describe(progress.MicrophoneDevice, progress.ComputerDevice, progress.AutoStopRemaining)
            : null;

        if (IsSetupVisible)
        {
            RefreshIdleMeters();
        }

        if (IsCaptureActive)
        {
            MicrophoneDbText = RecorderText.DecibelReadout(progress.MicrophoneLevel);
            ComputerDbText = RecorderText.DecibelReadout(progress.ComputerLevel);
            MicrophoneLiveLabel = RecorderText.LiveMeterLabel(
                "Microphone",
                string.IsNullOrWhiteSpace(progress.MicrophoneDevice?.DeviceName) ? SelectedMicrophone?.FriendlyName : progress.MicrophoneDevice.DeviceName);
            ComputerLiveLabel = RecorderText.LiveMeterLabel(
                "Computer",
                ComputerAudioMode == ComputerAudioMode.Process
                    ? SelectedApplication?.DisplayName
                    : string.IsNullOrWhiteSpace(progress.ComputerDevice?.DeviceName) ? SelectedOutputDevice?.FriendlyName : progress.ComputerDevice.DeviceName);
            LiveRecordingName = RecorderText.LiveRecordingName(progress.Destination);
            CapturingSummary = RecorderText.CapturingSummary(
                IsMicrophoneOn,
                ComputerAudioMode,
                SelectedApplication?.DisplayName,
                SelectedOutputDevice?.FriendlyName);
        }

        if (progress.State == RecordingState.Recording)
        {
            SampleLiveLevels(progress);
        }
        else if (progress.State is not RecordingState.Stopping)
        {
            ResetLiveLevels();
        }

        RefreshPlaybackValues();
    }

    private void OnSourceDisconnected(object? sender, EventArgs e)
    {
        _ = sender;
        _ = e;
        try
        {
            windowAlertService?.FlashTaskbarOnce();
        }
        catch (Exception exception)
        {
            logger.LogDebug(exception, "Could not flash the taskbar button");
        }
    }

    private void RefreshPlaybackValues()
    {
        updatingPlaybackPosition = true;
        PlaybackDurationSeconds = Math.Max(1, playbackService.Duration.TotalSeconds);
        if (!isScrubbingPlayback)
        {
            PlaybackPositionSeconds = playbackService.Position.TotalSeconds;
        }

        updatingPlaybackPosition = false;
        OnPropertyChanged(nameof(PlaybackPositionText));
        OnPropertyChanged(nameof(PlaybackDurationText));
        OnPropertyChanged(nameof(PlayPauseLabel));
        OnPropertyChanged(nameof(IsPlaybackPlaying));
        OnPropertyChanged(nameof(PlaybackClockText));

        // Keeps the transcript's playing-row highlight in step. It only touches properties when the
        // playing row changes, so this is cheap to call on every tick.
        Transcription.UpdatePlaybackPosition(playbackService.Position, playbackService.IsPlaying);
    }

    private void NotifyDerivedProperties()
    {
        OnPropertyChanged(nameof(IsSystemMode));
        OnPropertyChanged(nameof(IsProcessMode));
        OnPropertyChanged(nameof(IsSourceSelectionEnabled));
        OnPropertyChanged(nameof(IsSetupVisible));
        OnPropertyChanged(nameof(IsRecordingVisible));
        OnPropertyChanged(nameof(IsCompletedVisible));
        OnPropertyChanged(nameof(IsMainViewVisible));
        OnPropertyChanged(nameof(IsRecordingDetailsVisible));
        OnPropertyChanged(nameof(IsTranscriptPaneVisible));
        OnPropertyChanged(nameof(IsScrollingContentVisible));
        OnPropertyChanged(nameof(CanRecord));
        OnPropertyChanged(nameof(CanRenameRecording));
        OnPropertyChanged(nameof(CanDeleteRecording));
        OnPropertyChanged(nameof(CanImportRecording));
        OnPropertyChanged(nameof(IsLibraryActionEnabled));
        OnPropertyChanged(nameof(CanEditTags));
        OnPropertyChanged(nameof(CanManageTags));
        OnPropertyChanged(nameof(CompletedMetaLine));
        OnPropertyChanged(nameof(TranscriptMetaLine));
        OnPropertyChanged(nameof(PlaybackFileName));
        OnPropertyChanged(nameof(IsCaptureActive));
        OnPropertyChanged(nameof(IsMicrophoneOn));
        OnPropertyChanged(nameof(MicrophoneChipText));
        OnPropertyChanged(nameof(ComputerModeLabel));
        OnPropertyChanged(nameof(IsComputerAudioOn));
        RefreshInputMonitor();
    }

    // ---- Idle input meters ------------------------------------------------------------------------------

    /// <summary>
    /// Hands the monitor the target the policy asks for right now (null stops it). Called whenever a
    /// selection, the visible view, the recording state or the window state changes. An unchanged target
    /// is not re-sent, so the monitor's debounce only ever sees real changes.
    /// </summary>
    private void RefreshInputMonitor()
    {
        // The microphone test ends whenever the meters would not be showing; turning it off re-enters here.
        if (IsMicTestActive &&
            (!IsSetupVisible || WindowState == WindowState.Minimized || IsHiddenToTray || monitorSuspended))
        {
            IsMicTestActive = false;
            return;
        }

        if (inputMonitor is null)
        {
            return;
        }

        var target = InputMonitorPolicy.Decide(
            IsSetupVisible,
            WindowState == WindowState.Minimized || IsHiddenToTray,
            monitorSuspended,
            IsMicTestActive,
            SelectedMicrophone,
            ComputerAudioMode,
            SelectedOutputDevice,
            SelectedApplication);
        if (Equals(target, appliedMonitorTarget))
        {
            return;
        }

        appliedMonitorTarget = target;
        try
        {
            inputMonitor.SetTarget(target);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The input level monitor rejected a target change");
        }
    }

    /// <summary>
    /// Stops the idle meters and waits until their captures are closed. Never throws: a meter that is
    /// slow or broken to close must not stop a recording from starting.
    /// </summary>
    private async Task StopInputMonitorAsync()
    {
        if (inputMonitor is null)
        {
            return;
        }

        monitorSuspended = true;
        RefreshInputMonitor();
        try
        {
            await inputMonitor.StopAsync();
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Stopping the input level monitor failed; recording continues");
        }
    }

    /// <summary>Reads the monitor into the setup view's two meters; a dash while a source has no live level.</summary>
    private void RefreshIdleMeters()
    {
        if (inputMonitor is null)
        {
            return;
        }

        var levels = inputMonitor.Levels;
        if (IsMicTestActive && levels.MicrophoneState == InputMeterState.Live)
        {
            MicrophoneIdleFraction = AudioLevel.ToFraction(levels.Microphone);
            MicrophoneIdleText = AudioLevel.FormatDecibels(levels.Microphone);
        }
        else
        {
            MicrophoneIdleFraction = 0;
            MicrophoneIdleText = "—";
        }

        if (levels.ComputerState == InputMeterState.Live)
        {
            ComputerIdleFraction = AudioLevel.ToFraction(levels.Computer);
            ComputerIdleText = AudioLevel.FormatDecibels(levels.Computer);
        }
        else
        {
            ComputerIdleFraction = 0;
            ComputerIdleText = "—";
        }
    }

    /// <summary>Feeds the recording view's level graphs, one sample about every 120 ms.</summary>
    private void SampleLiveLevels(RecordingProgress progress)
    {
        var nowMs = Environment.TickCount64;
        if (microphoneSampler.TryTake(nowMs, progress.MicrophoneLevel, out var microphoneSample))
        {
            microphoneHistory.Add(microphoneSample);
            MicrophoneLevelBars = microphoneHistory.ToBars();
        }

        if (computerSampler.TryTake(nowMs, progress.ComputerLevel, out var computerSample))
        {
            computerHistory.Add(computerSample);
            ComputerLevelBars = computerHistory.ToBars();
        }
    }

    private void ResetLiveLevels()
    {
        microphoneHistory.Clear();
        computerHistory.Clear();
        microphoneSampler.Reset();
        computerSampler.Reset();
        if (MicrophoneLevelBars.Count != 0)
        {
            MicrophoneLevelBars = [];
        }

        if (ComputerLevelBars.Count != 0)
        {
            ComputerLevelBars = [];
        }
    }

    public void Dispose()
    {
        cudaPackOperation?.Cancel();
        cudaPackOperation?.Dispose();
        cudaPackOperation = null;
        updateOperation?.Cancel();
        updateOperation?.Dispose();
        updateOperation = null;
        librarySearchOperation?.Cancel();
        librarySearchOperation?.Dispose();
        librarySearchOperation = null;
        CancelWaveformLoad();
        Transcription.PropertyChanged -= OnTranscriptionPropertyChanged;
        Transcription.TranscriptSaved -= OnTranscriptSaved;
        Transcription.TranscriptionCompleted -= OnTranscriptionCompleted;
        DetachTranscriptionQueue();
        if (compressionScheduler is not null)
        {
            compressionScheduler.RecordingFilesChanged -= OnCompressionFilesChanged;
            compressionScheduler.StatusChanged -= OnCompressionStatusChanged;
        }

        if (hotkeyService is not null)
        {
            hotkeyService.HotkeyPressed -= OnGlobalHotkeyPressed;
            hotkeyService.StatusChanged -= OnGlobalHotkeyStatusChanged;
        }

        uiTimer.Stop();
        GC.SuppressFinalize(this);
    }
}

public sealed record RecordingSortOption(RecordingSortOrder Order, string DisplayName);
