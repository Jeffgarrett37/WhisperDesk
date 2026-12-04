using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Audio.Devices;
using WhisperDesk.Audio.Models;
using WhisperDesk.Core.Models;

namespace WhisperDesk.App.ViewModels;

/// <summary>
/// One source row on the recording view: which device the track is bound to, and the picker that
/// rebinds it while the recording runs. Capture itself stays in the audio layer; this only lists active
/// endpoints, asks <see cref="IRecordingService"/> to switch, and reports what happened.
/// </summary>
public sealed partial class LiveSourceViewModel : ObservableObject
{
    private readonly IAudioDeviceService deviceService;
    private readonly IRecordingService recordingService;
    private readonly ILogger logger;
    private LiveSourceViewModel? computerCompanion;
    private IReadOnlyList<AudioDeviceInfo> outputs = [];
    private string? currentDeviceId;
    private bool isRecording;
    private bool wasDisconnected;
    private bool lastSwitchAvailable;
    private bool lastCanApply;

    public LiveSourceViewModel(
        RecordingSourceKind kind,
        IAudioDeviceService deviceService,
        IRecordingService recordingService,
        ILogger logger)
    {
        Kind = kind;
        Title = kind == RecordingSourceKind.Microphone ? "Microphone" : "Computer audio";
        this.deviceService = deviceService;
        this.recordingService = recordingService;
        this.logger = logger;
    }

    public RecordingSourceKind Kind { get; }

    public string Title { get; }

    /// <summary>The devices offered in the picker, refreshed from Windows each time it opens.</summary>
    public ObservableCollection<AudioDeviceInfo> Devices { get; } = [];

    [ObservableProperty]
    private string deviceName = string.Empty;

    [ObservableProperty]
    private bool canSwitch;

    [ObservableProperty]
    private bool isDisconnected;

    [ObservableProperty]
    private bool isPickerOpen;

    [ObservableProperty]
    private bool isSwitching;

    [ObservableProperty]
    private string? errorText;

    [ObservableProperty]
    private AudioDeviceInfo? selectedDevice;

    /// <summary>The output endpoint of the same physical headset as <see cref="SelectedDevice"/>, when offered.</summary>
    [ObservableProperty]
    private AudioDeviceInfo? pairedOutput;

    [ObservableProperty]
    private bool alsoSwitchOutput = true;

    /// <summary>The "Switch" button is offered only while recording a source that follows a device.</summary>
    public bool IsSwitchAvailable => isRecording && CanSwitch;

    public bool OffersPairedOutput => PairedOutput is not null;

    public string PairedOutputLabel => PairedOutput is null ? string.Empty : $"Also switch computer audio to {PairedOutput.FriendlyName}";

    /// <summary>Raised when this source's device drops (rising edge), so the shell can alert the user.</summary>
    public event EventHandler? Disconnected;

    /// <summary>Lets the microphone row move the computer track to the same headset in one action.</summary>
    public void SetComputerCompanion(LiveSourceViewModel companion) => computerCompanion = companion;

    /// <summary>Refreshes from the polled progress snapshot (about 25 times a second; cheap when unchanged).</summary>
    public void Update(SourceDeviceStatus? status, bool recording)
    {
        isRecording = recording;
        currentDeviceId = status?.DeviceId;
        DeviceName = status?.DeviceName ?? string.Empty;
        CanSwitch = status?.CanSwitch ?? false;
        IsDisconnected = recording && (status?.Disconnected ?? false);
        var rapidRedrop = status?.RapidRedrop ?? false;
        if (!recording)
        {
            IsPickerOpen = false;
            ErrorText = null;
            wasDisconnected = false;
        }
        else if (IsDisconnected && !wasDisconnected)
        {
            wasDisconnected = true;
            if (!rapidRedrop)
            {
                // The endpoint that keeps reconnecting and dropping alerts once, on the first drop of the run.
                Disconnected?.Invoke(this, EventArgs.Empty);
            }

            if (CanSwitch && !(rapidRedrop && IsPickerOpen))
            {
                _ = OpenPickerObservedAsync();
            }
        }
        else if (!IsDisconnected)
        {
            wasDisconnected = false;
        }

        RefreshAvailability();
    }

    [RelayCommand]
    private async Task TogglePickerAsync()
    {
        if (IsPickerOpen)
        {
            IsPickerOpen = false;
            return;
        }

        await OpenPickerAsync();
    }

    [RelayCommand(CanExecute = nameof(CanApplySwitch))]
    private async Task ApplySwitchAsync()
    {
        var target = SelectedDevice;
        if (target is null || target.Id is null)
        {
            return;
        }

        IsSwitching = true;
        ErrorText = null;
        try
        {
            // Re-picking the working device only matters for the paired output below; the source itself
            // is left alone (the engine would also refuse, so no silent gap either way).
            if (!IsCurrentLiveDevice(target))
            {
                var result = await recordingService.SwitchSourceDeviceAsync(Kind, target);
                if (!result.Succeeded)
                {
                    ErrorText = result.Error ?? "The device could not be used.";
                    return;
                }
            }

            if (Kind == RecordingSourceKind.Microphone && OffersPairedOutput && AlsoSwitchOutput &&
                PairedOutput is not null && computerCompanion is { CanSwitch: true })
            {
                var paired = await recordingService.SwitchSourceDeviceAsync(RecordingSourceKind.ComputerAudio, PairedOutput);
                if (!paired.Succeeded)
                {
                    ErrorText = $"The microphone switched, but computer audio could not follow: {paired.Error}";
                    return;
                }
            }

            IsPickerOpen = false;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Switching the {Source} device failed", Kind);
            ErrorText = exception.Message;
        }
        finally
        {
            IsSwitching = false;
        }
    }

    /// <summary>
    /// Applying is pointless when the picker still shows the device the source is working on (it is
    /// preselected), unless a paired output is offered to move along with it. A dropped source may pick
    /// its own device again: that is the manual "retry now".
    /// </summary>
    private bool CanApplySwitch() =>
        isRecording && CanSwitch && !IsSwitching && SelectedDevice?.Id is not null
        && (!IsCurrentLiveDevice(SelectedDevice) || WouldSwitchPairedOutput());

    private bool IsCurrentLiveDevice(AudioDeviceInfo? device) =>
        !IsDisconnected && device?.Id is not null
        && string.Equals(device.Id, currentDeviceId, StringComparison.OrdinalIgnoreCase);

    private bool WouldSwitchPairedOutput() =>
        Kind == RecordingSourceKind.Microphone && OffersPairedOutput && AlsoSwitchOutput
        && computerCompanion is { CanSwitch: true };

    /// <summary>The fire-and-forget entry point for opening the picker on a drop; every exception is handled here.</summary>
    private async Task OpenPickerObservedAsync()
    {
        try
        {
            await OpenPickerAsync();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Opening the {Source} device picker failed", Kind);
        }
    }

    private async Task OpenPickerAsync()
    {
        ErrorText = null;
        IReadOnlyList<AudioDeviceInfo> listed;
        try
        {
            listed = Kind == RecordingSourceKind.Microphone
                ? await deviceService.GetMicrophonesAsync()
                : await deviceService.GetOutputDevicesAsync();
            outputs = Kind == RecordingSourceKind.Microphone
                ? await deviceService.GetOutputDevicesAsync()
                : listed;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Could not list {Source} devices for the picker", Kind);
            ErrorText = "The list of devices could not be read.";
            IsPickerOpen = true;
            return;
        }

        Devices.Clear();
        foreach (var device in listed)
        {
            Devices.Add(device);
        }

        SelectedDevice = Devices.FirstOrDefault(device => string.Equals(device.Id, currentDeviceId, StringComparison.OrdinalIgnoreCase))
            ?? Devices.FirstOrDefault();
        IsPickerOpen = true;
    }

    /// <summary>Raises change notifications only when the answers actually changed (this runs at the UI poll rate).</summary>
    private void RefreshAvailability()
    {
        var switchAvailable = IsSwitchAvailable;
        if (switchAvailable != lastSwitchAvailable)
        {
            lastSwitchAvailable = switchAvailable;
            OnPropertyChanged(nameof(IsSwitchAvailable));
        }

        var canApply = CanApplySwitch();
        if (canApply != lastCanApply)
        {
            lastCanApply = canApply;
            ApplySwitchCommand.NotifyCanExecuteChanged();
        }
    }

    partial void OnSelectedDeviceChanged(AudioDeviceInfo? value)
    {
        UpdatePairing(value);
        RefreshAvailability();
    }

    partial void OnCanSwitchChanged(bool value)
    {
        _ = value;
        RefreshAvailability();
    }

    partial void OnIsSwitchingChanged(bool value)
    {
        _ = value;
        RefreshAvailability();
    }

    partial void OnAlsoSwitchOutputChanged(bool value)
    {
        _ = value;
        RefreshAvailability();
    }

    partial void OnPairedOutputChanged(AudioDeviceInfo? value)
    {
        _ = value;
        OnPropertyChanged(nameof(OffersPairedOutput));
        OnPropertyChanged(nameof(PairedOutputLabel));
    }

    private void UpdatePairing(AudioDeviceInfo? microphone)
    {
        if (Kind != RecordingSourceKind.Microphone || microphone is null || computerCompanion is not { CanSwitch: true })
        {
            PairedOutput = null;
            return;
        }

        var paired = AudioDevicePairing.FindPairedOutput(microphone, outputs);
        if (paired is not null && string.Equals(paired.Id, computerCompanion.currentDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            // Computer audio is already on that headset; nothing to offer.
            paired = null;
        }

        PairedOutput = paired;
        if (paired is not null)
        {
            AlsoSwitchOutput = true;
        }
    }
}
