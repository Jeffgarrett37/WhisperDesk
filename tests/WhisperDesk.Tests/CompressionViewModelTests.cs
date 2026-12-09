using WhisperDesk.Audio.Compression;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Tests;

/// <summary>Stage 3: how the main view model hosts background compression (idle gate, settings, file-name sync).</summary>
public sealed class CompressionViewModelTests
{
    private sealed class SpyScheduler : IRecordingCompressionScheduler
    {
        public event EventHandler<RecordingFilesChangedEventArgs>? RecordingFilesChanged;

        public event EventHandler? StatusChanged;

        public ICompressionHost? Host { get; private set; }

        public int Starts { get; private set; }

        public int Requests { get; private set; }

        public bool Stopped { get; private set; }

        public string StatusText => "spy";

        public void Start(ICompressionHost host)
        {
            Starts++;
            Host = host;
        }

        public void RequestRun() => Requests++;

        public Task StopAsync()
        {
            Stopped = true;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void Raise(RecordingFilesChangedEventArgs e) => RecordingFilesChanged?.Invoke(this, e);

        public void RaiseStatus() => StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    [Fact]
    public async Task Initialize_StartsTheSchedulerOnce_AfterTheLibraryIsLoaded()
    {
        var spy = new SpyScheduler();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(compressionScheduler: spy);
        await fixture.CreateCompletedRecordingAsync("One");

        await fixture.ViewModel.InitializeAsync();

        Assert.Equal(1, spy.Starts);
        Assert.Same(fixture.ViewModel, spy.Host);
        Assert.Single(fixture.ViewModel.Recordings);
        Assert.True(spy.Host!.IsEnabled);
        Assert.Equal(14, spy.Host.OlderThanDays);
    }

    [Fact]
    public async Task Host_IsIdleWhenNothingIsHappening_AndNamesTheOpenRecording()
    {
        var spy = new SpyScheduler();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(compressionScheduler: spy);
        var recording = await fixture.CreateCompletedRecordingAsync("One");
        await fixture.ViewModel.InitializeAsync();

        Assert.True(spy.Host!.IsIdle);
        Assert.Null(spy.Host.OpenRecordingId);

        await fixture.SelectRecordingAsync(recording);

        Assert.True(spy.Host.IsIdle);
        Assert.Equal(recording.Metadata.Id, spy.Host.OpenRecordingId);
    }

    [Fact]
    public async Task Host_IsNotIdleWhileARecordingIsBeingMade()
    {
        var spy = new SpyScheduler();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(compressionScheduler: spy);
        await fixture.ViewModel.InitializeAsync();

        foreach (var state in new[] { RecordingState.Preparing, RecordingState.Recording, RecordingState.Stopping })
        {
            fixture.ViewModel.CurrentState = state;
            Assert.False(spy.Host!.IsIdle, $"{state} must not count as idle");
        }

        fixture.ViewModel.CurrentState = RecordingState.Completed;
        Assert.True(spy.Host!.IsIdle);
    }

    [Fact]
    public async Task Settings_DefaultToOnAtFourteenDays_AndPersistClamped()
    {
        var spy = new SpyScheduler();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(compressionScheduler: spy);
        await fixture.ViewModel.InitializeAsync();
        Assert.True(fixture.ViewModel.CompressOldRecordings);
        Assert.Equal(14, fixture.ViewModel.CompressAfterDays);

        fixture.ViewModel.CompressOldRecordings = false;
        fixture.ViewModel.CompressAfterDays = 9_999;
        await fixture.ViewModel.ShutdownAsync(default, maximized: false);

        Assert.False(fixture.SettingsStore.Current.CompressOldRecordings);
        Assert.Equal(365, fixture.SettingsStore.Current.CompressAfterDays);
        Assert.True(spy.Stopped);

        fixture.ViewModel.CompressAfterDays = 0;
        await fixture.ViewModel.ShutdownAsync(default, maximized: false);
        Assert.Equal(1, fixture.SettingsStore.Current.CompressAfterDays);
    }

    [Fact]
    public async Task Settings_OutOfRangeSavedDaysAreClampedOnLoad()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(compressionScheduler: new SpyScheduler());
        fixture.SettingsStore.Current.CompressAfterDays = -3;
        fixture.SettingsStore.Current.CompressOldRecordings = false;

        await fixture.ViewModel.InitializeAsync();

        Assert.Equal(1, fixture.ViewModel.CompressAfterDays);
        Assert.False(fixture.ViewModel.CompressOldRecordings);
    }

    [Fact]
    public async Task TurningTheSettingOn_AsksTheSchedulerForAPass_OnlyAfterStartup()
    {
        var spy = new SpyScheduler();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(compressionScheduler: spy);
        fixture.ViewModel.CompressOldRecordings = false;
        fixture.ViewModel.CompressOldRecordings = true;
        Assert.Equal(0, spy.Requests);

        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.CompressOldRecordings = false;
        fixture.ViewModel.CompressOldRecordings = true;

        Assert.Equal(1, spy.Requests);
    }

    [Fact]
    public async Task CompressedFileNames_ReachTheLibrary_SoALaterEditCannotWriteTheDeletedWavNameBack()
    {
        var spy = new SpyScheduler();
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(compressionScheduler: spy);
        var recording = await fixture.CreateCompletedRecordingAsync("Old one");
        await fixture.ViewModel.InitializeAsync();

        // What the background pass does on disk: a FLAC appears, the metadata names it, the WAV goes.
        var metadataFile = Path.Combine(recording.DirectoryPath, "recording.json");
        File.Move(Path.Combine(recording.DirectoryPath, "mix.wav"), Path.Combine(recording.DirectoryPath, "mix.flac"));
        var onDisk = (await fixture.Storage.TryLoadMetadataAsync(metadataFile))!;
        onDisk.MixFile = "mix.flac";
        await fixture.Storage.SaveMetadataAsync(new RecordingPaths(onDisk.Id, recording.DirectoryPath), onDisk);

        fixture.ViewModel.ApplyCompressedFileNames(new RecordingFilesChangedEventArgs(recording.Metadata.Id, null, null, "mix.flac"));
        await fixture.SelectRecordingAsync(recording);

        Assert.EndsWith("mix.flac", fixture.Playback.OpenedPath, StringComparison.Ordinal);
        fixture.ViewModel.RecordingName = "Renamed";
        await fixture.ViewModel.RenameRecordingCommand.ExecuteAsync(null);
        var reloaded = await fixture.Storage.TryLoadMetadataAsync(metadataFile);
        Assert.Equal("Renamed", reloaded?.Name);
        Assert.Equal("mix.flac", reloaded?.MixFile);
    }

    [Fact]
    public async Task OpeningARecordingWithAStaleWavName_FollowsTheMetadataOnDisk()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync(compressionScheduler: new SpyScheduler());
        var recording = await fixture.CreateCompletedRecordingAsync("Old one");
        await fixture.ViewModel.InitializeAsync();
        var metadataFile = Path.Combine(recording.DirectoryPath, "recording.json");
        File.Move(Path.Combine(recording.DirectoryPath, "mix.wav"), Path.Combine(recording.DirectoryPath, "mix.flac"));
        var onDisk = (await fixture.Storage.TryLoadMetadataAsync(metadataFile))!;
        onDisk.MixFile = "mix.flac";
        await fixture.Storage.SaveMetadataAsync(new RecordingPaths(onDisk.Id, recording.DirectoryPath), onDisk);

        // No change notification reached the view model (the in-memory name is still mix.wav).
        await fixture.SelectRecordingAsync(recording);

        Assert.EndsWith("mix.flac", fixture.Playback.OpenedPath, StringComparison.Ordinal);
        Assert.Null(fixture.ViewModel.ErrorMessage);
    }
}
