using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Audio.Devices;
using WhisperDesk.Audio.Playback;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Settings;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly IAudioDeviceService deviceService;
    private readonly IProcessApplicationService processService;
    private readonly IRecordingService recordingService;
    private readonly IPlaybackService playbackService;
    private readonly ISettingsStore settingsStore;
    private readonly IRecordingStorage recordingStorage;
    private readonly ILogger<MainWindowViewModel> logger;
    private readonly DispatcherTimer uiTimer;
    private ApplicationSettings settings = new();
    private bool updatingPlaybackPosition;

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
    private RecordingCatalogItem? currentRecording;

    [ObservableProperty]
    private double playbackPositionSeconds;

    [ObservableProperty]
    private double playbackDurationSeconds = 1;

    public MainWindowViewModel(
        IAudioDeviceService deviceService,
        IProcessApplicationService processService,
        IRecordingService recordingService,
        IPlaybackService playbackService,
        ISettingsStore settingsStore,
        IRecordingStorage recordingStorage,
        TranscriptionViewModel transcription,
        ILogger<MainWindowViewModel> logger)
    {
        this.deviceService = deviceService;
        this.processService = processService;
        this.recordingService = recordingService;
        this.playbackService = playbackService;
        this.settingsStore = settingsStore;
        this.recordingStorage = recordingStorage;
        Transcription = transcription;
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

    public TranscriptionViewModel Transcription { get; }

    public bool IsSystemMode => ComputerAudioMode == ComputerAudioMode.System;

    public bool IsProcessMode => ComputerAudioMode == ComputerAudioMode.Process;

    public bool IsSourceSelectionEnabled => !IsBusy && CurrentState is RecordingState.Idle or RecordingState.Completed or RecordingState.Error;

    public bool IsSetupVisible => CurrentRecording is null && CurrentState is not (RecordingState.Preparing or RecordingState.Recording or RecordingState.Stopping);

    public bool IsRecordingVisible => CurrentState is RecordingState.Preparing or RecordingState.Recording or RecordingState.Stopping;

    public bool IsCompletedVisible => CurrentRecording is not null && !IsRecordingVisible;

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

    public async Task InitializeAsync()
    {
        IsBusy = true;
        try
        {
            settings = await settingsStore.LoadAsync();
            await Transcription.LoadRecordingAsync(null, GetPreferredTranscriptionModel(), settings.TranscriptionLanguage);
            WindowWidth = settings.WindowWidth is >= 840 ? settings.WindowWidth.Value : 1120;
            WindowHeight = settings.WindowHeight is >= 620 ? settings.WindowHeight.Value : 760;
            ComputerAudioMode = settings.ComputerAudioMode;
            await RefreshDevicesCoreAsync(usePersistedSelection: true);
            await RefreshApplicationsCoreAsync();
            await RefreshHistoryAsync();
            if (!IsSupportedOperatingSystem)
            {
                ErrorMessage = PlatformMessage;
            }

            uiTimer.Start();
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
        }
    }

    public async Task ShutdownAsync(double width, double height)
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

        settings.SelectedMicrophoneDeviceId = SelectedMicrophone?.IsNone == true ? null : SelectedMicrophone?.Id;
        settings.SelectedMicrophoneFriendlyName = SelectedMicrophone?.FriendlyName;
        settings.ComputerAudioMode = ComputerAudioMode;
        settings.SelectedOutputDeviceId = SelectedOutputDevice?.Id;
        settings.SelectedOutputFriendlyName = SelectedOutputDevice?.FriendlyName;
        settings.RememberedProcessName = SelectedApplication?.ProcessName;
        settings.TranscriptionModel = Transcription.SelectedModel?.Model.ToString() ?? settings.TranscriptionModel;
        settings.TranscriptionLanguage = Transcription.SelectedLanguage;
        settings.WindowWidth = width;
        settings.WindowHeight = height;
        await settingsStore.SaveAsync(settings);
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
        if (item is null || IsRecordingVisible)
        {
            return;
        }

        try
        {
            await OpenRecordingAsync(item.Item);
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Recording could not be opened: {exception.Message}";
            logger.LogError(exception, "Failed to open recording {RecordingId}", item.Item.Metadata.Id);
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

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"/select,\"{CurrentRecording.MixPath}\"",
            UseShellExecute = true,
        });
    }

    [RelayCommand]
    private void NewRecording()
    {
        Transcription.CancelCommand.Execute(null);
        playbackService.Stop();
        CurrentRecording = null;
        recordingService.Reset();
        ErrorMessage = null;
        RefreshLiveValues();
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
        var history = await recordingStorage.GetHistoryAsync();
        Recordings.Clear();
        foreach (var recording in history)
        {
            Recordings.Add(new RecordingListItemViewModel(recording));
        }
    }

    private async Task OpenRecordingAsync(RecordingCatalogItem recording)
    {
        if (!File.Exists(recording.MixPath))
        {
            throw new FileNotFoundException("The mixed playback file is missing.", recording.MixPath);
        }

        await playbackService.OpenAsync(recording.MixPath);
        CurrentRecording = recording;
        await Transcription.LoadRecordingAsync(recording, GetPreferredTranscriptionModel(), settings.TranscriptionLanguage);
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
        PlaybackPositionSeconds = playbackService.Position.TotalSeconds;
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
        OnPropertyChanged(nameof(CanRecord));
    }
}
