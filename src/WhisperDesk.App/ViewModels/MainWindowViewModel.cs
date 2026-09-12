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
using WhisperDesk.Audio.Devices;
using WhisperDesk.Audio.Import;
using WhisperDesk.Audio.Playback;
using WhisperDesk.Audio.Recovery;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Settings;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Update;

namespace WhisperDesk.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly IAudioDeviceService deviceService;
    private readonly IProcessApplicationService processService;
    private readonly IRecordingService recordingService;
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
    private readonly AppVersionInfo appVersionInfo;
    private readonly ILogger<MainWindowViewModel> logger;
    private CancellationTokenSource? cudaPackOperation;
    private CancellationTokenSource? updateOperation;
    private string? pendingUpdateToken;
    private UpdateRelease? availableUpdate;
    private readonly DispatcherTimer uiTimer;
    private readonly List<RecordingCatalogItem> allRecordings = [];
    private readonly Dictionary<string, RecordingListItemViewModel> recordingItemsById = new(StringComparer.Ordinal);
    private ApplicationSettings settings = new();
    private bool updatingPlaybackPosition;

    // Set while the user drags the playback position slider so the 40 ms UI timer does not fight the
    // drag by writing the play cursor back over it. The view relays Thumb.DragStarted/DragCompleted.
    private bool isScrubbingPlayback;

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
    private string elapsedText = "00:00";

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
    private string recordingName = string.Empty;

    [ObservableProperty]
    private bool isSettingsVisible;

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
    private string updateStatusText = "Save a GitHub token to check this private repository for updates.";

    [ObservableProperty]
    private double updateProgress;

    [ObservableProperty]
    private bool isUpdateProgressIndeterminate;

    public IReadOnlyList<ComputeBackend> ComputeBackends { get; } = Enum.GetValues<ComputeBackend>();

    public string BackendRestartNotice => "Backend changes take effect after restarting WhisperDesk.";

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
        AppVersionInfo appVersionInfo,
        TranscriptionViewModel transcription,
        ILogger<MainWindowViewModel> logger)
    {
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
        this.appVersionInfo = appVersionInfo;
        Transcription = transcription;
        Transcription.PropertyChanged += OnTranscriptionPropertyChanged;
        this.logger = logger;

        uiTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(40),
        };
        uiTimer.Tick += (_, _) => RefreshLiveValues();
    }

    public ObservableCollection<AudioDeviceInfo> Microphones { get; } = [];

    public ObservableCollection<AudioDeviceInfo> OutputDevices { get; } = [];

    public ObservableCollection<ProcessApplicationInfo> Applications { get; } = [];

    public ObservableCollection<RecordingListItemViewModel> Recordings { get; } = [];

    public IReadOnlyList<RecordingSortOption> SortOrders { get; } =
    [
        new(RecordingSortOrder.Newest, "Newest first"),
        new(RecordingSortOrder.Oldest, "Oldest first"),
    ];

    public TranscriptionViewModel Transcription { get; }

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

    public bool CanRecord =>
        IsSetupVisible &&
        IsSourceSelectionEnabled &&
        IsSupportedOperatingSystem &&
        ((SelectedMicrophone is { IsNone: false, IsAvailable: true, Id: not null }) || ComputerAudioMode != ComputerAudioMode.None) &&
        (!IsSystemMode || SelectedOutputDevice is { IsAvailable: true, Id: not null }) &&
        (!IsProcessMode || SelectedApplication is not null);

    public bool IsSupportedOperatingSystem => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    public string PlatformMessage => IsSupportedOperatingSystem
        ? string.Empty
        : "WhisperDesk requires Windows 10 build 19041 or later for per-application audio capture.";

    public string PlaybackPositionText => RecordingListItemViewModel.FormatDuration(TimeSpan.FromSeconds(PlaybackPositionSeconds));

    public string PlaybackDurationText => RecordingListItemViewModel.FormatDuration(TimeSpan.FromSeconds(PlaybackDurationSeconds));

    public string CompletedDurationText => CurrentRecording is null ? "0:00" : RecordingListItemViewModel.FormatDuration(CurrentRecording.Duration);

    public string PlayPauseLabel => playbackService.IsPlaying ? "❚❚  Pause" : "▶  Play";

    public bool CanRenameRecording => CurrentRecording is not null && !IsBusy &&
        !string.IsNullOrWhiteSpace(RecordingName) &&
        !string.Equals(RecordingName.Trim(), CurrentRecording.DisplayName, StringComparison.Ordinal);

    public bool CanDeleteRecording => CurrentRecording is not null && !IsBusy && !Transcription.IsBusy;

    public bool CanImportRecording => !IsBusy && IsSourceSelectionEnabled;

    public bool IsLibraryActionEnabled => !IsBusy;

    public string RecordingsPath => recordingStorage.Paths.RecordingsDirectory;

    public string ModelsPath => recordingStorage.Paths.ModelsDirectory;

    public string LogsPath => recordingStorage.Paths.LogsDirectory;

    public string LogRetentionText => "Diagnostic logs are kept for 14 days and then deleted automatically.";

    public string AppVersion => appVersionInfo.DisplayVersion;

    public string OperatingSystemText => System.Runtime.InteropServices.RuntimeInformation.OSDescription;

    public string ArchitectureText => Environment.Is64BitProcess ? "x64" : "x86";

    public string LicenseStatusText =>
        "All rights reserved. No open-source license has been granted for WhisperDesk.";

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
            IncludePrereleaseUpdates = settings.IncludePrereleaseUpdates;
            CheckForUpdatesOnStartup = settings.CheckForUpdatesOnStartup;
            RefreshAccelerationStatus();
            await RefreshDevicesCoreAsync(usePersistedSelection: true);
            await RefreshApplicationsCoreAsync();
            await RecoverInterruptedRecordingsAsync();
            await RefreshHistoryAsync();
            var savedToken = await updateCredentialStore.LoadAsync();
            HasSavedUpdateToken = savedToken is not null;
            if (HasSavedUpdateToken && !(CheckForUpdatesOnStartup && savedToken is not null))
            {
                UpdateStatusText = "GitHub token saved. Update checks are manual unless startup checks are enabled.";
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

        // Deliberately not awaited: a slow or black-hole GitHub connection must not delay the window
        // becoming visible and responsive. The method observes all of its own exceptions.
        if (CheckForUpdatesOnStartup && HasSavedUpdateToken)
        {
            _ = RunStartupUpdateCheckAsync();
        }
    }

    private async Task RunStartupUpdateCheckAsync()
    {
        try
        {
            var token = await updateCredentialStore.LoadAsync();
            if (token is not null)
            {
                await CheckForUpdatesCoreAsync(token);
            }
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
        settings.TranscriptionModel = Transcription.SelectedModel?.Model.ToString() ?? settings.TranscriptionModel;
        settings.TranscriptionLanguage = Transcription.SelectedLanguage;
        settings.LibrarySortOrder = LibrarySortOrder;
        settings.DefaultExportFormat = Transcription.SelectedExportFormat.ToString();
        settings.AutomaticallyTranscribeAfterRecording = AutoTranscribeAfterRecording;
        settings.RecoverInterruptedRecordingsOnStartup = RecoverInterruptedRecordings;
        settings.ComputeBackend = SelectedComputeBackend.ToString();
        settings.GpuDeviceIndex = Math.Max(0, Transcription.GpuDeviceIndex);
        settings.TranscriptionThreadCount = Math.Max(0, Transcription.ThreadCount);
        settings.UseFlashAttention = Transcription.UseFlashAttention;
        settings.IdentifySpeakers = Transcription.IdentifySpeakers;
        settings.ExpectedSpeakerCount = Math.Max(0, Transcription.ExpectedSpeakerCount);
        settings.SpeakerMatchThreshold = Math.Clamp(Transcription.SpeakerMatchThreshold, 0.3, 0.9);
        settings.TranscriptViewMode = Transcription.IsSpeakerView ? "Speakers" : "Segments";
        settings.IncludePrereleaseUpdates = IncludePrereleaseUpdates;
        settings.CheckForUpdatesOnStartup = CheckForUpdatesOnStartup;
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
            if (CurrentState == RecordingState.Error)
            {
                recordingService.Reset();
            }

            var request = new RecordingRequest(SelectedMicrophone, ComputerAudioMode, SelectedOutputDevice, SelectedApplication);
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
        }
    }

    [RelayCommand]
    private async Task StopRecordingAsync()
    {
        if (CurrentState is not (RecordingState.Preparing or RecordingState.Recording))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var recording = await recordingService.StopAsync();
            if (recording is not null)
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
    }

    [RelayCommand]
    private void StopPlayback()
    {
        playbackService.Stop();
        RefreshPlaybackValues();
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

    public void SetUpdateToken(string token) => pendingUpdateToken = token;

    public async Task SaveUpdateTokenAsync()
    {
        if (string.IsNullOrWhiteSpace(pendingUpdateToken))
        {
            UpdateStatusText = "Enter a GitHub token before saving.";
            return;
        }

        try
        {
            await updateCredentialStore.SaveAsync(pendingUpdateToken);
            pendingUpdateToken = null;
            HasSavedUpdateToken = true;
            UpdateStatusText = "GitHub update token saved securely for this Windows user.";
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
            UpdateStatusText = "GitHub update token cleared.";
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
        if (token is null)
        {
            UpdateStatusText = "Save a GitHub token before checking for updates.";
            return;
        }

        await CheckForUpdatesCoreAsync(token);
    }

    private async Task CheckForUpdatesCoreAsync(string token)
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
            logger.LogError(exception, "Authenticated GitHub update check failed");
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
        if (token is null)
        {
            UpdateStatusText = "The saved GitHub token is missing. Save it again before downloading.";
            return;
        }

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
        _ = value;
        OnPropertyChanged(nameof(CanRecord));
    }

    partial void OnSelectedOutputDeviceChanged(AudioDeviceInfo? value)
    {
        _ = value;
        OnPropertyChanged(nameof(CanRecord));
    }

    partial void OnSelectedApplicationChanged(ProcessApplicationInfo? value)
    {
        _ = value;
        OnPropertyChanged(nameof(CanRecord));
    }

    partial void OnCurrentStateChanged(RecordingState value)
    {
        _ = value;
        NotifyDerivedProperties();
    }

    partial void OnIsSettingsVisibleChanged(bool value)
    {
        _ = value;
        NotifyDerivedProperties();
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
        _ = value;
        NotifyDerivedProperties();
        OnPropertyChanged(nameof(CompletedDurationText));
    }

    partial void OnPlaybackPositionSecondsChanged(double value)
    {
        if (!updatingPlaybackPosition)
        {
            playbackService.Seek(TimeSpan.FromSeconds(value));
        }

        OnPropertyChanged(nameof(PlaybackPositionText));
    }

    partial void OnLibrarySearchTextChanged(string value)
    {
        _ = value;
        ApplyLibraryFilter();
    }

    partial void OnLibrarySortOrderChanged(RecordingSortOrder value)
    {
        _ = value;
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
    }

    private void OnTranscriptionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TranscriptionViewModel.IsBusy))
        {
            // Deleting the open recording must not race an in-flight transcription's file access.
            OnPropertyChanged(nameof(CanDeleteRecording));
            return;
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
    }

    private async Task RefreshDevicesCoreAsync(bool usePersistedSelection)
    {
        var previousMicrophoneId = usePersistedSelection ? settings.SelectedMicrophoneDeviceId : SelectedMicrophone?.Id;
        var previousMicrophoneName = usePersistedSelection ? settings.SelectedMicrophoneFriendlyName : SelectedMicrophone?.FriendlyName;
        var previousOutputId = usePersistedSelection ? settings.SelectedOutputDeviceId : SelectedOutputDevice?.Id;
        var previousOutputName = usePersistedSelection ? settings.SelectedOutputFriendlyName : SelectedOutputDevice?.FriendlyName;

        var microphoneDevices = await deviceService.GetMicrophonesAsync();
        var outputDevices = await deviceService.GetOutputDevicesAsync();
        Microphones.Clear();
        Microphones.Add(AudioDeviceInfo.None);
        foreach (var device in microphoneDevices)
        {
            Microphones.Add(device);
        }

        var microphoneResolution = DeviceSelectionResolver.ResolveMicrophone(Microphones, previousMicrophoneId, previousMicrophoneName);
        if (!microphoneResolution.Selection.IsAvailable)
        {
            Microphones.Insert(1, microphoneResolution.Selection);
        }

        SelectedMicrophone = microphoneResolution.Selection;

        OutputDevices.Clear();
        foreach (var device in outputDevices)
        {
            OutputDevices.Add(device);
        }

        var outputResolution = DeviceSelectionResolver.ResolveOutput(OutputDevices, previousOutputId, previousOutputName);
        SelectedOutputDevice = outputResolution.Selection;
        SelectionNotice = microphoneResolution.Notice ?? outputResolution.Notice;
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
            recordingItemsById[result.Recording.Metadata.Id] = new RecordingListItemViewModel(result.Recording)
            {
                TranscriptStatus = result.Status,
            };
        }

        ApplyLibraryFilter();
    }

    private void ApplyLibraryFilter()
    {
        var filtered = RecordingLibraryQuery.Apply(allRecordings, LibrarySearchText, LibrarySortOrder);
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
    }

    private async Task OpenRecordingAsync(RecordingCatalogItem recording)
    {
        if (!File.Exists(recording.MixPath))
        {
            throw new FileNotFoundException("The mixed playback file is missing.", recording.MixPath);
        }

        isScrubbingPlayback = false;
        await playbackService.OpenAsync(recording.MixPath);
        CurrentRecording = recording;
        RecordingName = recording.DisplayName;
        await Transcription.LoadRecordingAsync(recording, GetPreferredTranscriptionModel(), settings.TranscriptionLanguage);
        RefreshPlaybackValues();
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

    private void RefreshLiveValues()
    {
        var progress = recordingService.Progress;
        CurrentState = progress.State;
        ElapsedText = progress.Elapsed.TotalHours >= 1
            ? progress.Elapsed.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
            : progress.Elapsed.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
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
        RefreshPlaybackValues();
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
        OnPropertyChanged(nameof(CanRecord));
        OnPropertyChanged(nameof(CanRenameRecording));
        OnPropertyChanged(nameof(CanDeleteRecording));
        OnPropertyChanged(nameof(CanImportRecording));
        OnPropertyChanged(nameof(IsLibraryActionEnabled));
    }

    public void Dispose()
    {
        cudaPackOperation?.Cancel();
        cudaPackOperation?.Dispose();
        cudaPackOperation = null;
        updateOperation?.Cancel();
        updateOperation?.Dispose();
        updateOperation = null;
        Transcription.PropertyChanged -= OnTranscriptionPropertyChanged;
        uiTimer.Stop();
        GC.SuppressFinalize(this);
    }
}

public sealed record RecordingSortOption(RecordingSortOrder Order, string DisplayName);
