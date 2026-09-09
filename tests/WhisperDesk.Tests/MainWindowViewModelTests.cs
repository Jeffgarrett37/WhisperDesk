using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Audio.Import;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;

namespace WhisperDesk.Tests;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public async Task Search_FiltersRecordingsByName()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.CreateCompletedRecordingAsync("Weekly Standup");
        await fixture.CreateCompletedRecordingAsync("Sprint Planning");
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.LibrarySearchText = "standup";

        Assert.Single(fixture.ViewModel.Recordings);
        Assert.Equal("Weekly Standup", fixture.ViewModel.Recordings[0].NameLabel);
    }

    [Fact]
    public async Task SortOrder_TogglesBetweenNewestAndOldestFirst()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.CreateCompletedRecordingAsync("Older", DateTimeOffset.Now.AddHours(-2));
        await fixture.CreateCompletedRecordingAsync("Newer", DateTimeOffset.Now);
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.LibrarySortOrder = RecordingSortOrder.Newest;
        Assert.Equal("Newer", fixture.ViewModel.Recordings[0].NameLabel);

        fixture.ViewModel.LibrarySortOrder = RecordingSortOrder.Oldest;
        Assert.Equal("Older", fixture.ViewModel.Recordings[0].NameLabel);
    }

    [Fact]
    public async Task Rename_UpdatesStorageAndRecordingList()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Original Name");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        fixture.ViewModel.RecordingName = "Renamed";
        await fixture.ViewModel.RenameRecordingCommand.ExecuteAsync(null);

        Assert.Equal("Renamed", fixture.ViewModel.CurrentRecording?.DisplayName);
        Assert.Equal("Renamed", fixture.ViewModel.Recordings.Single().NameLabel);
        var reloaded = await fixture.Storage.TryLoadMetadataAsync(Path.Combine(recording.DirectoryPath, "recording.json"));
        Assert.Equal("Renamed", reloaded?.Name);
    }

    [Fact]
    public async Task Delete_DeclinedConfirmation_KeepsRecording()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Keep Me");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        fixture.DialogService.ConfirmDeleteResult = false;

        await fixture.ViewModel.DeleteRecordingCommand.ExecuteAsync(null);

        Assert.True(Directory.Exists(recording.DirectoryPath));
        Assert.NotNull(fixture.ViewModel.CurrentRecording);
        Assert.Single(await fixture.Storage.GetHistoryAsync());
    }

    [Fact]
    public async Task Delete_AcceptedConfirmation_RemovesRecording()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Remove Me");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        fixture.DialogService.ConfirmDeleteResult = true;

        await fixture.ViewModel.DeleteRecordingCommand.ExecuteAsync(null);

        Assert.False(Directory.Exists(recording.DirectoryPath));
        Assert.Null(fixture.ViewModel.CurrentRecording);
        Assert.Empty(await fixture.Storage.GetHistoryAsync());
        Assert.Empty(fixture.ViewModel.Recordings);
    }

    [Fact]
    public async Task Import_ProducesPlayableLibraryEntry()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();
        var sourcePath = Path.Combine(fixture.Temporary.Path, "clip.wav");
        WriteMonoPcmWave(sourcePath);
        fixture.DialogService.AudioImportPath = sourcePath;

        await fixture.ViewModel.ImportRecordingCommand.ExecuteAsync(null);

        Assert.NotNull(fixture.ViewModel.CurrentRecording);
        Assert.True(File.Exists(fixture.ViewModel.CurrentRecording!.MixPath));
        Assert.Equal(fixture.ViewModel.CurrentRecording.MixPath, fixture.Playback.OpenedPath);
        Assert.Single(fixture.ViewModel.Recordings);
    }

    [Fact]
    public async Task TranscriptStatus_PopulatesAfterTranscription()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Transcribe Me");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        Assert.False(fixture.ViewModel.Recordings.Single().HasTranscriptStatus);

        await fixture.ViewModel.Transcription.TranscribeCommand.ExecuteAsync(null);

        Assert.True(fixture.ViewModel.Recordings.Single().HasTranscriptStatus);
        Assert.Equal("Transcribed", fixture.ViewModel.Recordings.Single().TranscriptStatusLabel);
    }

    private static void WriteMonoPcmWave(string path)
    {
        using var writer = new NAudio.Wave.WaveFileWriter(path, new NAudio.Wave.WaveFormat(16_000, 16, 1));
        writer.Write(new byte[16_000 * sizeof(short)]);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private Fixture(
            TemporaryDirectory temporary,
            RecordingStorage storage,
            IRecordingImportService importService,
            FakeDesktopDialogService dialogService,
            FakePlaybackService playback,
            MainWindowViewModel viewModel)
        {
            Temporary = temporary;
            Storage = storage;
            ImportService = importService;
            DialogService = dialogService;
            Playback = playback;
            ViewModel = viewModel;
        }

        public TemporaryDirectory Temporary { get; }

        public RecordingStorage Storage { get; }

        public IRecordingImportService ImportService { get; }

        public FakeDesktopDialogService DialogService { get; }

        public FakePlaybackService Playback { get; }

        public MainWindowViewModel ViewModel { get; }

        public static Task<Fixture> CreateAsync()
        {
            var temporary = new TemporaryDirectory();
            var appDataPaths = new AppDataPaths(temporary.Path);
            var storage = new RecordingStorage(appDataPaths);
            var transcriptRepository = new TranscriptRepository();
            var importService = new RecordingImportService(storage, NullLogger<RecordingImportService>.Instance);
            var dialogService = new FakeDesktopDialogService();
            var playback = new FakePlaybackService();
            var transcription = new TranscriptionViewModel(
                new StubModelManager(),
                new StubTranscriptionEngine(),
                transcriptRepository,
                new TranscriptExporter(),
                playback,
                dialogService,
                new FakeClipboardService(),
                NullLogger<TranscriptionViewModel>.Instance);

            var viewModel = new MainWindowViewModel(
                new NoOpAudioDeviceService(),
                new NoOpProcessApplicationService(),
                new NoOpRecordingService(),
                playback,
                new InMemorySettingsStore(),
                storage,
                importService,
                dialogService,
                transcriptRepository,
                transcription,
                NullLogger<MainWindowViewModel>.Instance);

            return Task.FromResult(new Fixture(temporary, storage, importService, dialogService, playback, viewModel));
        }

        public async Task<RecordingCatalogItem> CreateCompletedRecordingAsync(string name, DateTimeOffset? createdAt = null)
        {
            var timestamp = createdAt ?? DateTimeOffset.Now;
            var paths = await Storage.CreateSessionAsync(timestamp);
            var metadata = new RecordingMetadata
            {
                Id = paths.Id,
                CreatedAt = timestamp,
                Name = name,
                State = RecordingState.Completed,
                DurationMs = 3_000,
                MixFile = "mix.wav",
                Microphone = new MicrophoneMetadata { Enabled = true, File = "mic.wav" },
                ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
            };
            await File.WriteAllBytesAsync(paths.MixFile, [0]);
            await Storage.SaveMetadataAsync(paths, metadata);
            return new RecordingCatalogItem(paths.DirectoryPath, metadata);
        }

        public async Task SelectRecordingAsync(RecordingCatalogItem recording)
        {
            var item = ViewModel.Recordings.Single(candidate => candidate.Item.Metadata.Id == recording.Metadata.Id);
            await ViewModel.SelectRecordingCommand.ExecuteAsync(item);
        }

        public ValueTask DisposeAsync()
        {
            Temporary.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
