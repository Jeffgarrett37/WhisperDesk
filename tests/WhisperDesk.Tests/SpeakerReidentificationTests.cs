using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Speakers;

namespace WhisperDesk.Tests;

public sealed class SpeakerReidentificationTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static TranscriptSegment Segment(string id, TranscriptSource source, double start, double end, string text, string? speakerId = null) => new()
    {
        Id = id,
        Source = source,
        Start = S(start),
        End = S(end),
        OriginalText = text + " (orig)",
        Text = text,
        SpeakerId = speakerId,
    };

    /// <summary>You (mic) at 1 s and 9 s; Computer: a, b (computer-1 "Host"), c (computer-2).</summary>
    private static Transcript BuildTranscript(string recordingId = "rec")
    {
        var transcript = new Transcript
        {
            RecordingId = recordingId,
            GeneratedAt = DateTimeOffset.Now,
            Language = "en",
            Segments =
            [
                Segment("m1", TranscriptSource.You, 1, 2, "hello"),
                Segment("a", TranscriptSource.Computer, 3, 4, "alpha", "computer-1"),
                Segment("b", TranscriptSource.Computer, 5, 6, "beta", "computer-1"),
                Segment("c", TranscriptSource.Computer, 7, 8, "gamma", "computer-2"),
                Segment("m2", TranscriptSource.You, 9, 10, "bye"),
            ],
        };
        TranscriptSpeakers.EnsureConsistent(transcript);
        transcript.Speakers.Single(speaker => speaker.Id == "computer-1").Name = "Host";
        return transcript;
    }

    private sealed class FakePreprocessor : IAudioPreprocessor
    {
        public List<string> Created { get; } = [];

        public async Task<PreprocessedAudio> PrepareAsync(string sourcePath, string recordingDirectory, string sourceName, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            var directory = Path.Combine(recordingDirectory, ".transcription-work");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, $"{sourceName}.wav");
            await File.WriteAllBytesAsync(path, [0], cancellationToken);
            Created.Add(path);
            return new PreprocessedAudio(path, TimeSpan.FromSeconds(10));
        }
    }

    private sealed class Service : IDisposable
    {
        public Service(bool modelsInstalled = true)
        {
            Directory = new TemporaryDirectory();
            Diarizer = new StubSpeakerDiarizer();
            Preprocessor = new FakePreprocessor();
            Models = new StubSpeakerModelManager { IsInstalled = modelsInstalled };
            State = new RecordingStateMachine();
            Reidentifier = new SpeakerReidentifier(
                Preprocessor,
                Diarizer,
                Models,
                new WhisperAccelerationManager(new AppDataPaths(Directory.Path)),
                State,
                NullLogger<SpeakerReidentifier>.Instance);
        }

        public TemporaryDirectory Directory { get; }

        public StubSpeakerDiarizer Diarizer { get; }

        public FakePreprocessor Preprocessor { get; }

        public StubSpeakerModelManager Models { get; }

        public RecordingStateMachine State { get; }

        public SpeakerReidentifier Reidentifier { get; }

        public SpeakerReidentificationRequest Request(Transcript transcript, int expected = 0) =>
            new(transcript, Directory.Path, Path.Combine(Directory.Path, "computer.wav"), TranscriptSource.Computer, expected, 0.8, 0);

        public void Dispose() => Directory.Dispose();
    }

    [Fact]
    public async Task Reidentify_ReassignsOnlyComputerSpeakerIds_AndKeepsTextTimingsAndMic()
    {
        using var service = new Service();
        var transcript = BuildTranscript();
        // a and c now share one voice; b is another.
        service.Diarizer.Enqueue([
            new SpeakerSpan(S(0), S(4.5), 1),
            new SpeakerSpan(S(4.5), S(6.5), 0),
            new SpeakerSpan(S(6.5), S(10), 1),
        ]);

        var result = await service.Reidentifier.ReidentifyAsync(service.Request(transcript));

        Assert.Equal(["you", "computer-1", "computer-2", "computer-1", "you"], result.Segments.Select(segment => segment.SpeakerId));
        for (var i = 0; i < transcript.Segments.Count; i++)
        {
            Assert.Equal(transcript.Segments[i].Text, result.Segments[i].Text);
            Assert.Equal(transcript.Segments[i].OriginalText, result.Segments[i].OriginalText);
            Assert.Equal(transcript.Segments[i].Start, result.Segments[i].Start);
            Assert.Equal(transcript.Segments[i].End, result.Segments[i].End);
            Assert.Equal(transcript.Segments[i].Id, result.Segments[i].Id);
        }

        Assert.Equal("You", result.Speakers.Single(speaker => speaker.Id == "you").Name);
        Assert.Equal(1, service.Diarizer.CallCount);
    }

    [Fact]
    public async Task Reidentify_DoesNotMutateTheInputTranscript()
    {
        using var service = new Service();
        var transcript = BuildTranscript();
        service.Diarizer.Enqueue([new SpeakerSpan(S(0), S(10), 0)]);

        var result = await service.Reidentifier.ReidentifyAsync(service.Request(transcript));

        Assert.NotSame(transcript, result);
        Assert.Equal("computer-2", transcript.Segments[3].SpeakerId);
        Assert.Equal("Host", transcript.Speakers.Single(speaker => speaker.Id == "computer-1").Name);
        Assert.Equal(2, transcript.Speakers.Count(speaker => speaker.Source == TranscriptSource.Computer));
    }

    [Fact]
    public async Task Reidentify_KeepsAUserRenamedNameForTheSpeakerThatMapsOntoIt()
    {
        using var service = new Service();
        var transcript = BuildTranscript();
        // Old computer-1 ("Host") owned a and b; now cluster 5 owns a and b, cluster 2 owns c.
        service.Diarizer.Enqueue([
            new SpeakerSpan(S(0), S(6.5), 5),
            new SpeakerSpan(S(6.5), S(10), 2),
        ]);

        var result = await service.Reidentifier.ReidentifyAsync(service.Request(transcript));

        Assert.Equal("Host", result.Speakers.Single(speaker => speaker.Id == "computer-1").Name);
        Assert.Equal("Speaker 1", result.Speakers.Single(speaker => speaker.Id == "computer-2").Name);
    }

    [Fact]
    public async Task Reidentify_DropsSpeakersThatNoLongerHaveSegments()
    {
        using var service = new Service();
        var transcript = BuildTranscript();
        service.Diarizer.Enqueue([new SpeakerSpan(S(0), S(10), 0)]);

        var result = await service.Reidentifier.ReidentifyAsync(service.Request(transcript));

        Assert.Equal(["computer-1", "you"], result.Speakers.Select(speaker => speaker.Id).Order());
    }

    [Fact]
    public async Task Reidentify_RemovesItsTemporaryAudioAfterwards()
    {
        using var service = new Service();
        service.Diarizer.Enqueue([new SpeakerSpan(S(0), S(10), 0)]);

        await service.Reidentifier.ReidentifyAsync(service.Request(BuildTranscript()));

        Assert.Single(service.Preprocessor.Created);
        Assert.False(File.Exists(service.Preprocessor.Created[0]));
    }

    [Fact]
    public async Task Reidentify_Cancelled_ThrowsAndLeavesTheInputUntouched()
    {
        using var service = new Service();
        var transcript = BuildTranscript();
        service.Diarizer.SimulateUncancellableDelay = TimeSpan.FromMilliseconds(300);
        using var cancellation = new CancellationTokenSource();

        var task = service.Reidentifier.ReidentifyAsync(service.Request(transcript), null, cancellation.Token);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal(["computer-1", "computer-1", "computer-2"], transcript.Segments.Where(s => s.Source == TranscriptSource.Computer).Select(s => s.SpeakerId));
    }

    [Fact]
    public async Task Reidentify_OneSpeakerRequested_SkipsTheDiarizerAndNeedsNoModels()
    {
        using var service = new Service(modelsInstalled: false);

        var result = await service.Reidentifier.ReidentifyAsync(service.Request(BuildTranscript(), expected: 1));

        Assert.Equal(0, service.Diarizer.CallCount);
        Assert.Equal(["computer-1"], result.Segments.Where(s => s.Source == TranscriptSource.Computer).Select(s => s.SpeakerId).Distinct());
    }

    [Fact]
    public async Task Reidentify_WithoutModels_Throws()
    {
        using var service = new Service(modelsInstalled: false);

        await Assert.ThrowsAsync<FileNotFoundException>(() => service.Reidentifier.ReidentifyAsync(service.Request(BuildTranscript())));
    }

    [Fact]
    public async Task Reidentify_NoDiarizationResult_ThrowsInsteadOfWipingSpeakers()
    {
        using var service = new Service();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.Reidentifier.ReidentifyAsync(service.Request(BuildTranscript())));
    }

    [Fact]
    public async Task Reidentify_MicrophoneSourceIsRefused()
    {
        using var service = new Service();
        var request = service.Request(BuildTranscript()) with { Source = TranscriptSource.You };

        await Assert.ThrowsAsync<ArgumentException>(() => service.Reidentifier.ReidentifyAsync(request));
    }

    [Fact]
    public async Task Reidentify_DuringCapture_IsRefused()
    {
        using var service = new Service();
        service.State.TransitionTo(RecordingState.Preparing);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.Reidentifier.ReidentifyAsync(service.Request(BuildTranscript())));
    }

    // ---- The view model ----------------------------------------------------------------------------------

    private sealed class VmFixture : IAsyncDisposable
    {
        private VmFixture(TemporaryDirectory temporary, RecordingCatalogItem recording, TranscriptionViewModel viewModel, TranscriptRepository repository, StubSpeakerReidentifier reidentifier, StubSpeakerModelManager models)
        {
            Temporary = temporary;
            Recording = recording;
            ViewModel = viewModel;
            Repository = repository;
            Reidentifier = reidentifier;
            Models = models;
        }

        public TemporaryDirectory Temporary { get; }

        public RecordingCatalogItem Recording { get; }

        public TranscriptionViewModel ViewModel { get; }

        public TranscriptRepository Repository { get; }

        public StubSpeakerReidentifier Reidentifier { get; }

        public StubSpeakerModelManager Models { get; }

        public static async Task<VmFixture> CreateAsync(bool withComputerAudio = true)
        {
            var temporary = new TemporaryDirectory();
            var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
            var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
            var metadata = new RecordingMetadata
            {
                Id = paths.Id,
                CreatedAt = DateTimeOffset.Now,
                Name = "Reid",
                State = RecordingState.Completed,
                DurationMs = 10_000,
                MixFile = "mix.wav",
                Microphone = new MicrophoneMetadata { Enabled = true, File = "mic.wav" },
                ComputerAudio = withComputerAudio
                    ? new ComputerAudioMetadata { Mode = ComputerAudioMode.System, File = "computer.wav" }
                    : new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
            };
            await File.WriteAllBytesAsync(paths.MixFile, [0]);
            await storage.SaveMetadataAsync(paths, metadata);
            var recording = new RecordingCatalogItem(paths.DirectoryPath, metadata);
            var repository = new TranscriptRepository();
            await repository.SaveAsync(recording.DirectoryPath, BuildTranscript(metadata.Id));
            var reidentifier = new StubSpeakerReidentifier();
            var models = new StubSpeakerModelManager();
            var viewModel = new TranscriptionViewModel(
                new StubModelManager(),
                new StubTranscriptionEngine(),
                repository,
                new TranscriptExporter(),
                new FakePlaybackService(),
                new FakeDesktopDialogService(),
                new FakeClipboardService(),
                new WhisperAccelerationManager(new AppDataPaths(temporary.Path)),
                models,
                new StubSpeechModelManager(),
                reidentifier,
                NullLogger<TranscriptionViewModel>.Instance);
            await viewModel.LoadRecordingAsync(recording, TranscriptionModel.SmallEn, "auto");
            return new VmFixture(temporary, recording, viewModel, repository, reidentifier, models);
        }

        public ValueTask DisposeAsync()
        {
            ViewModel.Dispose();
            Temporary.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task Command_IsEnabledWithATranscriptComputerAudioAndModels()
    {
        await using var fixture = await VmFixture.CreateAsync();

        Assert.True(fixture.ViewModel.ReidentifySpeakersCommand.CanExecute(null));
        Assert.Null(fixture.ViewModel.ReidentifyDisabledReason);
    }

    [Fact]
    public async Task Command_IsDisabledWithAnExplanation_ForEachBlockingCondition()
    {
        await using var fixture = await VmFixture.CreateAsync();

        fixture.Models.IsInstalled = false;
        fixture.ViewModel.RefreshModelsForSettings();
        Assert.False(fixture.ViewModel.ReidentifySpeakersCommand.CanExecute(null));
        Assert.Contains("Download the speaker models in Settings", fixture.ViewModel.ReidentifyTooltip);

        // One requested speaker needs no models, so it is allowed again.
        fixture.ViewModel.ExpectedSpeakerCount = 1;
        Assert.True(fixture.ViewModel.ReidentifySpeakersCommand.CanExecute(null));
        fixture.ViewModel.ExpectedSpeakerCount = 0;
        fixture.Models.IsInstalled = true;
        fixture.ViewModel.RefreshModelsForSettings();
        Assert.True(fixture.ViewModel.ReidentifySpeakersCommand.CanExecute(null));

        fixture.ViewModel.IsCaptureActive = true;
        Assert.False(fixture.ViewModel.ReidentifySpeakersCommand.CanExecute(null));
        Assert.Contains("recording", fixture.ViewModel.ReidentifyTooltip);
        fixture.ViewModel.IsCaptureActive = false;

        fixture.ViewModel.IsShowingOriginal = true;
        Assert.False(fixture.ViewModel.ReidentifySpeakersCommand.CanExecute(null));
        fixture.ViewModel.IsShowingOriginal = false;

        fixture.ViewModel.Transcript = null;
        Assert.False(fixture.ViewModel.ReidentifySpeakersCommand.CanExecute(null));
    }

    [Fact]
    public async Task Command_IsDisabledWhenTheRecordingHasNoComputerAudio()
    {
        await using var fixture = await VmFixture.CreateAsync(withComputerAudio: false);

        Assert.False(fixture.ViewModel.ReidentifySpeakersCommand.CanExecute(null));
        Assert.Contains("no computer or imported audio", fixture.ViewModel.ReidentifyTooltip);
    }

    [Fact]
    public async Task Run_SavesTheNewSpeakers_AndKeepsTextAndTimings()
    {
        await using var fixture = await VmFixture.CreateAsync();
        fixture.ViewModel.ExpectedSpeakerCount = 3;
        fixture.ViewModel.SpeakerMatchThreshold = 0.6;
        fixture.Reidentifier.Result = request =>
        {
            var changed = BuildTranscript(request.Transcript.RecordingId);
            foreach (var segment in changed.Segments.Where(segment => segment.Source == TranscriptSource.Computer))
            {
                segment.SpeakerId = "computer-3";
            }

            changed.Speakers.Add(new TranscriptSpeaker { Id = "computer-3", Name = "Speaker 9", Source = TranscriptSource.Computer });
            return changed;
        };

        await fixture.ViewModel.ReidentifySpeakersCommand.ExecuteAsync(null);

        var request = Assert.Single(fixture.Reidentifier.Requests);
        Assert.Equal(TranscriptSource.Computer, request.Source);
        Assert.Equal(3, request.ExpectedSpeakerCount);
        Assert.Equal(0.6, request.MatchThreshold);
        Assert.EndsWith("computer.wav", request.AudioPath);

        var stored = await fixture.Repository.TryLoadAsync(fixture.Recording.DirectoryPath);
        Assert.NotNull(stored);
        Assert.Equal(["computer-3", "computer-3", "computer-3"], stored.Segments.Where(s => s.Source == TranscriptSource.Computer).Select(s => s.SpeakerId));
        Assert.Equal(["hello", "alpha", "beta", "gamma", "bye"], stored.Segments.Select(s => s.Text));
        Assert.Same(stored.RecordingId, stored.RecordingId);
        Assert.Contains("Speakers identified", fixture.ViewModel.StatusMessage);
        Assert.False(fixture.ViewModel.IsReidentifying);
        Assert.Contains(fixture.ViewModel.Speakers, speaker => speaker.Id == "computer-3");
        Assert.Equal(fixture.ViewModel.Turns.Count, fixture.ViewModel.Turns.Count);
    }

    [Fact]
    public async Task Cancel_LeavesTheStoredAndLoadedTranscriptUntouched()
    {
        await using var fixture = await VmFixture.CreateAsync();
        fixture.Reidentifier.Gate = new TaskCompletionSource();
        var loaded = fixture.ViewModel.Transcript;

        var run = fixture.ViewModel.ReidentifySpeakersCommand.ExecuteAsync(null);
        Assert.True(fixture.ViewModel.IsReidentifying);
        Assert.True(fixture.ViewModel.IsBusy);
        Assert.False(fixture.ViewModel.ReidentifySpeakersCommand.CanExecute(null));
        Assert.True(fixture.ViewModel.CanCancel);

        fixture.ViewModel.CancelCommand.Execute(null);
        await run;

        Assert.False(fixture.ViewModel.IsReidentifying);
        Assert.Same(loaded, fixture.ViewModel.Transcript);
        Assert.Contains("canceled", fixture.ViewModel.StatusMessage);
        var stored = await fixture.Repository.TryLoadAsync(fixture.Recording.DirectoryPath);
        Assert.Equal(["computer-1", "computer-1", "computer-2"], stored!.Segments.Where(s => s.Source == TranscriptSource.Computer).Select(s => s.SpeakerId));
    }

    [Fact]
    public async Task Failure_ReportsAnErrorAndKeepsTheTranscript()
    {
        await using var fixture = await VmFixture.CreateAsync();
        fixture.Reidentifier.Result = _ => throw new InvalidOperationException("boom");
        var loaded = fixture.ViewModel.Transcript;

        await fixture.ViewModel.ReidentifySpeakersCommand.ExecuteAsync(null);

        Assert.Same(loaded, fixture.ViewModel.Transcript);
        Assert.Contains("boom", fixture.ViewModel.ErrorMessage);
        Assert.False(fixture.ViewModel.IsReidentifying);
    }

    [Fact]
    public async Task UnsavedEdits_AreSavedBeforeTheRunStarts()
    {
        await using var fixture = await VmFixture.CreateAsync();
        Assert.False(fixture.ViewModel.HasUnsavedChanges);
        fixture.ViewModel.Transcript!.Segments[1].Text = "alpha, edited";
        Assert.True(fixture.ViewModel.HasUnsavedChanges);

        await fixture.ViewModel.ReidentifySpeakersCommand.ExecuteAsync(null);

        // The reidentifier saw the edit, and the stored file carries it.
        Assert.Equal("alpha, edited", Assert.Single(fixture.Reidentifier.Requests).Transcript.Segments[1].Text);
        var stored = await fixture.Repository.TryLoadAsync(fixture.Recording.DirectoryPath);
        Assert.Equal("alpha, edited", stored!.Segments[1].Text);
        Assert.Equal("alpha (orig)", stored.Segments[1].OriginalText);
        Assert.False(fixture.ViewModel.HasUnsavedChanges);
    }
}
