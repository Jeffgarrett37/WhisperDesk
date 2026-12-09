using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Audio.Devices;
using WhisperDesk.Audio.Models;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Tests;

public sealed class LiveSourceViewModelTests
{
    private static readonly AudioDeviceInfo OldMic = new("mic-old", "Old headset", ContainerId: "c-old");
    private static readonly AudioDeviceInfo PolyMic = new("mic-poly", "Poly V4310 mic", ContainerId: "c-poly");
    private static readonly AudioDeviceInfo PolySpeakers = new("out-poly", "Poly V4310 speakers", ContainerId: "c-poly");
    private static readonly AudioDeviceInfo OldSpeakers = new("out-old", "Old speakers", ContainerId: "c-old");
    private static readonly AudioDeviceInfo Dock = new("out-dock", "Dock speakers", ContainerId: "c-dock");

    [Fact]
    public void FindPairedOutput_MatchesByContainerId_AndIgnoresUnknownOnes()
    {
        Assert.Equal(PolySpeakers, AudioDevicePairing.FindPairedOutput(PolyMic, [OldSpeakers, PolySpeakers, Dock]));
        Assert.Null(AudioDevicePairing.FindPairedOutput(PolyMic, [OldSpeakers, Dock]));
        Assert.Null(AudioDevicePairing.FindPairedOutput(new AudioDeviceInfo("m", "No container"), [new AudioDeviceInfo("o", "Out")]));
        Assert.Null(AudioDevicePairing.FindPairedOutput(PolyMic, [PolySpeakers with { IsAvailable = false }]));
    }

    [Fact]
    public async Task OpeningThePicker_ListsActiveDevices_AndPreselectsTheCurrentOne()
    {
        var harness = new Harness();
        harness.Microphone.Update(harness.MicStatus(), recording: true);

        await harness.Microphone.TogglePickerCommand.ExecuteAsync(null);

        Assert.True(harness.Microphone.IsPickerOpen);
        Assert.Equal([OldMic, PolyMic], harness.Microphone.Devices);
        Assert.Equal(OldMic, harness.Microphone.SelectedDevice);
        Assert.True(harness.Microphone.IsSwitchAvailable);
    }

    [Fact]
    public async Task ApplyIsDisabled_WhileThePickerStillShowsTheWorkingDevice()
    {
        var harness = new Harness();
        harness.Update();
        await harness.Microphone.TogglePickerCommand.ExecuteAsync(null);

        // The current device is preselected: applying it would only reopen a working endpoint.
        Assert.Equal(OldMic, harness.Microphone.SelectedDevice);
        Assert.False(harness.Microphone.ApplySwitchCommand.CanExecute(null));

        harness.Microphone.SelectedDevice = PolyMic;
        Assert.True(harness.Microphone.ApplySwitchCommand.CanExecute(null));

        harness.Microphone.SelectedDevice = OldMic;
        Assert.False(harness.Microphone.ApplySwitchCommand.CanExecute(null));
        Assert.Empty(harness.Recording.Calls);
    }

    [Fact]
    public async Task ADroppedSource_MayPickItsOwnDeviceAgain_AsARetryNow()
    {
        var harness = new Harness();
        harness.Update();
        harness.Microphone.Update(new SourceDeviceStatus("mic-old", "Old headset", CanSwitch: true, Disconnected: true), recording: true);
        await WaitUntilAsync(() => harness.Microphone.IsPickerOpen);
        Assert.Equal(OldMic, harness.Microphone.SelectedDevice);
        Assert.True(harness.Microphone.ApplySwitchCommand.CanExecute(null));

        await harness.Microphone.ApplySwitchCommand.ExecuteAsync(null);
        Assert.Equal([(RecordingSourceKind.Microphone, "mic-old")], harness.Recording.Calls);

        // Once it is back, the same selection is the working device again.
        harness.Microphone.Update(harness.MicStatus(), recording: true);
        harness.Microphone.SelectedDevice = OldMic;
        Assert.False(harness.Microphone.ApplySwitchCommand.CanExecute(null));
    }

    [Fact]
    public async Task ReapplyingTheWorkingMicrophone_OnlyMovesThePairedOutput_WhenOneIsOffered()
    {
        var harness = new Harness();
        harness.Microphone.Update(new SourceDeviceStatus("mic-poly", "Poly V4310 mic", true, false), recording: true);
        harness.Computer.Update(new SourceDeviceStatus("out-old", "Old speakers", true, false), recording: true);
        await harness.Microphone.TogglePickerCommand.ExecuteAsync(null);
        Assert.Equal(PolyMic, harness.Microphone.SelectedDevice);

        // Microphone already on the Poly headset, computer audio is not: moving the speakers is worthwhile.
        Assert.True(harness.Microphone.OffersPairedOutput);
        Assert.True(harness.Microphone.ApplySwitchCommand.CanExecute(null));
        await harness.Microphone.ApplySwitchCommand.ExecuteAsync(null);

        Assert.Equal([(RecordingSourceKind.ComputerAudio, "out-poly")], harness.Recording.Calls);

        harness.Microphone.AlsoSwitchOutput = false;
        Assert.False(harness.Microphone.ApplySwitchCommand.CanExecute(null));
    }

    [Fact]
    public async Task SwitchingTheMicrophone_OffersTheSameHeadsetsOutput_AndSwitchesBothTogether()
    {
        var harness = new Harness();
        harness.Update();
        await harness.Microphone.TogglePickerCommand.ExecuteAsync(null);

        harness.Microphone.SelectedDevice = PolyMic;

        Assert.True(harness.Microphone.OffersPairedOutput);
        Assert.Equal(PolySpeakers, harness.Microphone.PairedOutput);
        Assert.True(harness.Microphone.AlsoSwitchOutput);
        Assert.Contains("Poly V4310 speakers", harness.Microphone.PairedOutputLabel, StringComparison.Ordinal);

        await harness.Microphone.ApplySwitchCommand.ExecuteAsync(null);

        Assert.Equal(
            [(RecordingSourceKind.Microphone, "mic-poly"), (RecordingSourceKind.ComputerAudio, "out-poly")],
            harness.Recording.Calls);
        Assert.False(harness.Microphone.IsPickerOpen);
        Assert.Null(harness.Microphone.ErrorText);
    }

    [Fact]
    public async Task UncheckingThePairedOutput_SwitchesOnlyTheMicrophone()
    {
        var harness = new Harness();
        harness.Update();
        await harness.Microphone.TogglePickerCommand.ExecuteAsync(null);
        harness.Microphone.SelectedDevice = PolyMic;
        harness.Microphone.AlsoSwitchOutput = false;

        await harness.Microphone.ApplySwitchCommand.ExecuteAsync(null);

        Assert.Equal([(RecordingSourceKind.Microphone, "mic-poly")], harness.Recording.Calls);
    }

    [Fact]
    public async Task NoPairedOutputIsOffered_InProcessMode_WhenTheComputerTrackCannotSwitch()
    {
        var harness = new Harness();
        harness.Microphone.Update(harness.MicStatus(), recording: true);
        harness.Computer.Update(new SourceDeviceStatus(null, "Teams", CanSwitch: false, Disconnected: false), recording: true);
        await harness.Microphone.TogglePickerCommand.ExecuteAsync(null);

        harness.Microphone.SelectedDevice = PolyMic;

        Assert.False(harness.Microphone.OffersPairedOutput);
        Assert.False(harness.Computer.IsSwitchAvailable);
    }

    [Fact]
    public async Task NoPairedOutputIsOffered_WhenComputerAudioAlreadyUsesThatHeadset()
    {
        var harness = new Harness();
        harness.Microphone.Update(harness.MicStatus(), recording: true);
        harness.Computer.Update(new SourceDeviceStatus("out-poly", "Poly V4310 speakers", true, false), recording: true);
        await harness.Microphone.TogglePickerCommand.ExecuteAsync(null);

        harness.Microphone.SelectedDevice = PolyMic;

        Assert.False(harness.Microphone.OffersPairedOutput);
    }

    [Fact]
    public async Task AFailedSwitch_KeepsThePickerOpen_AndShowsTheReason()
    {
        var harness = new Harness();
        harness.Update();
        harness.Recording.Result = new SourceSwitchResult(false, "device busy");
        await harness.Microphone.TogglePickerCommand.ExecuteAsync(null);
        harness.Microphone.SelectedDevice = PolyMic;

        await harness.Microphone.ApplySwitchCommand.ExecuteAsync(null);

        Assert.True(harness.Microphone.IsPickerOpen);
        Assert.Equal("device busy", harness.Microphone.ErrorText);
        Assert.False(harness.Microphone.IsSwitching);
    }

    [Fact]
    public async Task ADroppedDevice_RaisesTheAlertOnce_AndOpensThePickerByItself()
    {
        var harness = new Harness();
        var alerts = 0;
        harness.Microphone.Disconnected += (_, _) => alerts++;
        harness.Update();

        var dropped = new SourceDeviceStatus("mic-old", "Old headset", CanSwitch: true, Disconnected: true);
        harness.Microphone.Update(dropped, recording: true);
        harness.Microphone.Update(dropped, recording: true); // the next UI tick must not re-alert
        await WaitUntilAsync(() => harness.Microphone.IsPickerOpen);

        Assert.Equal(1, alerts);
        Assert.True(harness.Microphone.IsDisconnected);
        Assert.Equal([OldMic, PolyMic], harness.Microphone.Devices);

        // A second drop after recovery alerts again.
        harness.Microphone.Update(harness.MicStatus(), recording: true);
        Assert.False(harness.Microphone.IsDisconnected);
        harness.Microphone.Update(dropped, recording: true);
        Assert.Equal(2, alerts);
    }

    [Fact]
    public async Task AFlappingDevice_FlashesOnTheFirstDropOnly_AndDoesNotReopenAnOpenPicker()
    {
        var harness = new Harness();
        var alerts = 0;
        harness.Microphone.Disconnected += (_, _) => alerts++;
        harness.Update();

        harness.Microphone.Update(new SourceDeviceStatus("mic-old", "Old headset", true, true), recording: true);
        await WaitUntilAsync(() => harness.Microphone.IsPickerOpen);
        Assert.Equal(1, alerts);

        // It reconnects and drops again quickly: the policy now reports a rapid re-drop.
        var rapidOk = new SourceDeviceStatus("mic-old", "Old headset", true, false, RapidRedrop: true);
        var rapidLost = new SourceDeviceStatus("mic-old", "Old headset", true, true, RapidRedrop: true);
        harness.Microphone.SelectedDevice = PolyMic; // the user is mid-choice in the open picker
        for (var cycle = 0; cycle < 3; cycle++)
        {
            harness.Microphone.Update(rapidOk, recording: true);
            harness.Microphone.Update(rapidLost, recording: true);
        }

        Assert.Equal(1, alerts);
        Assert.Equal(PolyMic, harness.Microphone.SelectedDevice);
        Assert.True(harness.Microphone.IsDisconnected);
    }

    [Fact]
    public void Banner_NamesWhichSourceLostItsDevice()
    {
        var ok = new SourceDeviceStatus("a", "A", true, false);
        var lost = new SourceDeviceStatus("b", "Poly V4310", true, true);

        Assert.Null(RecordingAlerts.Describe(ok, ok));
        Assert.Null(RecordingAlerts.Describe(null, null));
        Assert.Equal(
            "Microphone disconnected (Poly V4310) — pick another device or wait for it to come back.",
            RecordingAlerts.Describe(lost, ok));
        Assert.StartsWith("Computer audio disconnected", RecordingAlerts.Describe(ok, lost), StringComparison.Ordinal);
        Assert.StartsWith("Microphone and computer audio disconnected", RecordingAlerts.Describe(lost, lost), StringComparison.Ordinal);
    }

    [Fact]
    public void Banner_AddsTheAutoStopCountdown_WhenNoSourceIsRunning()
    {
        var lost = new SourceDeviceStatus("a", "Poly V4310", true, true);
        var processLost = new SourceDeviceStatus(null, "Teams", false, true);
        var remaining = TimeSpan.FromSeconds(252);

        Assert.EndsWith(
            "Recording stops in 4:12 unless a device is selected.",
            RecordingAlerts.Describe(lost, lost, remaining),
            StringComparison.Ordinal);

        // A track that follows an application cannot be re-pointed, so the wording does not offer a picker.
        var text = RecordingAlerts.Describe(null, processLost);
        Assert.Contains("will be silent", text, StringComparison.Ordinal);
        Assert.DoesNotContain("pick another device", text, StringComparison.Ordinal);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the condition.");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task Controls_AreHiddenAfterTheRecordingEnds()
    {
        var harness = new Harness();
        harness.Update();
        await harness.Microphone.TogglePickerCommand.ExecuteAsync(null);

        harness.Microphone.Update(null, recording: false);

        Assert.False(harness.Microphone.IsPickerOpen);
        Assert.False(harness.Microphone.IsSwitchAvailable);
    }

    private sealed class Harness
    {
        public Harness()
        {
            Devices = new FakeDeviceService { Microphones = [OldMic, PolyMic], Outputs = [OldSpeakers, PolySpeakers, Dock] };
            Recording = new RecordingSwitchSpy();
            Microphone = new LiveSourceViewModel(RecordingSourceKind.Microphone, Devices, Recording, NullLogger.Instance);
            Computer = new LiveSourceViewModel(RecordingSourceKind.ComputerAudio, Devices, Recording, NullLogger.Instance);
            Microphone.SetComputerCompanion(Computer);
        }

        public FakeDeviceService Devices { get; }

        public RecordingSwitchSpy Recording { get; }

        public LiveSourceViewModel Microphone { get; }

        public LiveSourceViewModel Computer { get; }

        public SourceDeviceStatus MicStatus() => new("mic-old", "Old headset", CanSwitch: true, Disconnected: false);

        public void Update()
        {
            Microphone.Update(MicStatus(), recording: true);
            Computer.Update(new SourceDeviceStatus("out-old", "Old speakers", CanSwitch: true, Disconnected: false), recording: true);
        }
    }

    private sealed class FakeDeviceService : IAudioDeviceService
    {
        public IReadOnlyList<AudioDeviceInfo> Microphones { get; set; } = [];

        public IReadOnlyList<AudioDeviceInfo> Outputs { get; set; } = [];

        public string? DefaultMicrophoneId { get; set; }

        public Task<string?> GetDefaultMicrophoneIdAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(DefaultMicrophoneId);

        public Task<IReadOnlyList<AudioDeviceInfo>> GetMicrophonesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Microphones);

        public Task<IReadOnlyList<AudioDeviceInfo>> GetOutputDevicesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Outputs);
    }

    private sealed class RecordingSwitchSpy : IRecordingService
    {
        public List<(RecordingSourceKind Source, string DeviceId)> Calls { get; } = [];

        public SourceSwitchResult Result { get; set; } = new(true, null);

        public RecordingProgress Progress { get; } = new(RecordingState.Recording, TimeSpan.Zero, 0f, 0f, true, true, "Recording", null);

        public RecordingCatalogItem? LastRecording => null;

        public Task StartAsync(RecordingRequest request, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<RecordingCatalogItem?> StopAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<RecordingCatalogItem?>(null);

        public Task<SourceSwitchResult> SwitchSourceDeviceAsync(
            RecordingSourceKind source,
            AudioDeviceInfo device,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((source, device.Id!));
            return Task.FromResult(Result);
        }

        public RecordingMarker? AddMarker() => null;

        public void Reset()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
