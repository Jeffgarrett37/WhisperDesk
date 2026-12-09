using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Speakers;

namespace WhisperDesk.Tests;

public sealed class RememberedVoicesTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>A unit vector at <paramref name="degrees"/> in the first two dimensions, so cosines are easy to reason about.</summary>
    private static float[] Unit(double degrees)
    {
        var radians = degrees * Math.PI / 180d;
        return [(float)Math.Cos(radians), (float)Math.Sin(radians), 0f];
    }

    private static SpeakerVoiceCentroid Centroid(double degrees, double seconds = 30) => new(Unit(degrees), seconds);

    private static Voiceprint Voice(string name, double degrees, string? id = null, double seconds = 30) =>
        new(id ?? name.ToLowerInvariant(), name, Unit(degrees), seconds, DateTimeOffset.UnixEpoch);

    private static JsonVoiceprintStore NewStore(TemporaryDirectory directory) =>
        new(new AppDataPaths(directory.Path), NullLogger<JsonVoiceprintStore>.Instance);

    private static TranscriptSegment Segment(string id, TranscriptSource source, double start, double end, string text, string? speakerId = null) => new()
    {
        Id = id,
        Source = source,
        Start = S(start),
        End = S(end),
        OriginalText = text,
        Text = text,
        SpeakerId = speakerId,
    };

    /// <summary>You (mic), then computer-1 and computer-2 with default names and in-memory centroids.</summary>
    private static Transcript BuildTranscript(double firstDegrees = 0, double secondDegrees = 90)
    {
        var transcript = new Transcript
        {
            RecordingId = "rec",
            GeneratedAt = DateTimeOffset.Now,
            Language = "en",
            Segments =
            [
                Segment("m1", TranscriptSource.You, 0, 1, "hello"),
                Segment("a", TranscriptSource.Computer, 2, 4, "alpha", "computer-1"),
                Segment("b", TranscriptSource.Computer, 5, 7, "beta", "computer-2"),
            ],
        };
        TranscriptSpeakers.EnsureConsistent(transcript);
        transcript.SpeakerCentroids["computer-1"] = Centroid(firstDegrees);
        transcript.SpeakerCentroids["computer-2"] = Centroid(secondDegrees);
        return transcript;
    }

    private static string NameOf(Transcript transcript, string id) => transcript.Speakers.Single(speaker => speaker.Id == id).Name;

    // ---- the store ----------------------------------------------------------------------------

    [Fact]
    public async Task Store_RoundTripsAVoice_AndStartsEmpty()
    {
        using var directory = new TemporaryDirectory();
        using var store = NewStore(directory);
        Assert.Empty(await store.ListAsync());

        var saved = await store.RememberAsync("Alice", Centroid(10, 42));

        using var reloaded = NewStore(directory);
        var voice = Assert.Single(await reloaded.ListAsync());
        Assert.Equal(saved.Id, voice.Id);
        Assert.Equal("Alice", voice.Name);
        Assert.Equal(42, voice.SampleSeconds);
        Assert.Equal(Unit(10), voice.Embedding);
        Assert.True(File.Exists(Path.Combine(directory.Path, "Voices", "voices.json")));
    }

    [Fact]
    public async Task Store_WritesAtomically_LeavingNoTemporaryFile()
    {
        using var directory = new TemporaryDirectory();
        using var store = NewStore(directory);

        await store.RememberAsync("Alice", Centroid(0));
        await store.RememberAsync("Bob", Centroid(45));

        var voicesDirectory = Path.Combine(directory.Path, "Voices");
        Assert.Equal(["voices.json"], Directory.GetFiles(voicesDirectory).Select(Path.GetFileName));
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(voicesDirectory, "voices.json")));
        Assert.Equal(2, document.RootElement.GetProperty("voices").GetArrayLength());
    }

    [Fact]
    public async Task Store_LeavesTheOldFileIntact_WhenAWriteCannotComplete()
    {
        using var directory = new TemporaryDirectory();
        using var store = NewStore(directory);
        await store.RememberAsync("Alice", Centroid(0));
        var file = Path.Combine(directory.Path, "Voices", "voices.json");
        var before = await File.ReadAllTextAsync(file);

        // A stale temporary file from a crashed write must not be mistaken for the real file.
        await File.WriteAllTextAsync(file + ".tmp", "{ half written");

        var voice = Assert.Single(await store.ListAsync());
        Assert.Equal("Alice", voice.Name);
        Assert.Equal(before, await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task Store_MovesACorruptFileAside_AndTreatsItAsEmpty()
    {
        using var directory = new TemporaryDirectory();
        var voicesDirectory = Path.Combine(directory.Path, "Voices");
        Directory.CreateDirectory(voicesDirectory);
        await File.WriteAllTextAsync(Path.Combine(voicesDirectory, "voices.json"), "this is not json {{{");
        using var store = NewStore(directory);

        Assert.Empty(await store.ListAsync());

        Assert.False(File.Exists(Path.Combine(voicesDirectory, "voices.json")));
        Assert.Single(Directory.GetFiles(voicesDirectory, "voices.json.corrupt-*"));

        // The store keeps working afterwards.
        await store.RememberAsync("Alice", Centroid(0));
        Assert.Single(await store.ListAsync());
    }

    [Fact]
    public async Task Store_RememberingTheSameNameAgain_MergesWeightedAndRenormalizes()
    {
        using var directory = new TemporaryDirectory();
        using var store = NewStore(directory);
        var first = await store.RememberAsync("Alice", Centroid(0, seconds: 30));

        var merged = await store.RememberAsync("  alice ", Centroid(90, seconds: 10));

        var voice = Assert.Single(await store.ListAsync());
        Assert.Equal(first.Id, merged.Id);
        Assert.Equal("Alice", voice.Name);
        Assert.Equal(40, voice.SampleSeconds);

        // 30 s at 0 degrees and 10 s at 90 degrees: (30, 10) / |(30, 10)|.
        var norm = Math.Sqrt(30d * 30d + 10d * 10d);
        Assert.Equal(30d / norm, voice.Embedding[0], 4);
        Assert.Equal(10d / norm, voice.Embedding[1], 4);
        Assert.Equal(1d, voice.Embedding.Sum(value => (double)value * value), 4);
    }

    [Fact]
    public async Task Store_RenameAndDelete()
    {
        using var directory = new TemporaryDirectory();
        using var store = NewStore(directory);
        var alice = await store.RememberAsync("Alice", Centroid(0));
        var bob = await store.RememberAsync("Bob", Centroid(90));

        Assert.False(await store.RenameAsync(alice.Id, "bob"), "a name another voice already has is refused");
        Assert.False(await store.RenameAsync(alice.Id, "   "));
        Assert.False(await store.RenameAsync("missing", "Carol"));
        Assert.True(await store.RenameAsync(alice.Id, "Alicia"));
        Assert.Equal(["Alicia", "Bob"], (await store.ListAsync()).Select(voice => voice.Name));

        Assert.True(await store.DeleteAsync(bob.Id));
        Assert.False(await store.DeleteAsync(bob.Id));
        Assert.Equal(["Alicia"], (await store.ListAsync()).Select(voice => voice.Name));
    }

    [Fact]
    public void VoiceMath_MergeOfDifferentLengths_KeepsTheNewerPrint()
    {
        var merged = VoiceMath.Merge([1f, 0f], 10, [0f, 0f, 1f], 5);

        Assert.Equal([0f, 0f, 1f], merged.Embedding);
        Assert.Equal(5, merged.Seconds);
    }

    // ---- matching -----------------------------------------------------------------------------

    [Fact]
    public void Matcher_ThresholdIsInclusive_AndBelowItNothingMatches()
    {
        // cos(40 degrees) = 0.766 (matches), cos(60 degrees) = 0.5 (does not), at the 0.6 threshold.
        var matches = VoiceMatcher.MatchSpeakers([("s1", Unit(0))], [Voice("Near", 40), Voice("Far", 60)]);

        Assert.Equal("Near", Assert.Single(matches).Voice.Name);
        Assert.Empty(VoiceMatcher.MatchSpeakers([("s1", Unit(0))], [Voice("Far", 60)]));
        Assert.Equal(0.6, VoiceMatcher.AutoNameThreshold);
    }

    [Fact]
    public void Matcher_IsOneToOne_AndTheBestMatchWins()
    {
        // Both speakers are closest to Xavier, but s1 is closer, so s1 takes Xavier and s2 settles for Yolanda.
        var voices = new[] { Voice("Xavier", 0), Voice("Yolanda", 60) };
        var speakers = new[] { ("s1", Unit(5)), ("s2", Unit(30)) };

        var matches = VoiceMatcher.MatchSpeakers(speakers, voices).OrderBy(match => match.SpeakerId).ToList();

        Assert.Equal(["Xavier", "Yolanda"], matches.Select(match => match.Voice.Name));
        Assert.Equal(["s1", "s2"], matches.Select(match => match.SpeakerId));
    }

    [Fact]
    public void Matcher_AVoiceNamesAtMostOneSpeaker()
    {
        var matches = VoiceMatcher.MatchSpeakers([("s1", Unit(0)), ("s2", Unit(10))], [Voice("Only", 0)]);

        var match = Assert.Single(matches);
        Assert.Equal("s1", match.SpeakerId);
    }

    [Fact]
    public void Matcher_TiesAreBrokenDeterministically()
    {
        // Two voices with identical prints: the one sorting first by name always wins, whatever the input order.
        var bob = Voice("Bob", 0, id: "2");
        var alice = Voice("Alice", 0, id: "1");

        var forward = VoiceMatcher.MatchSpeakers([("s1", Unit(0))], [bob, alice]);
        var backward = VoiceMatcher.MatchSpeakers([("s1", Unit(0))], [alice, bob]);

        Assert.Equal("Alice", Assert.Single(forward).Voice.Name);
        Assert.Equal("Alice", Assert.Single(backward).Voice.Name);

        // Two speakers tied for one voice: the lower speaker id wins.
        var speakers = VoiceMatcher.MatchSpeakers([("computer-2", Unit(0)), ("computer-1", Unit(0))], [alice]);
        Assert.Equal("computer-1", Assert.Single(speakers).SpeakerId);
    }

    [Fact]
    public void Matcher_SkipsVoicesFromAnotherEmbeddingSize()
    {
        var odd = new Voiceprint("v", "Odd", [1f, 0f], 10, DateTimeOffset.UnixEpoch);

        Assert.Empty(VoiceMatcher.MatchSpeakers([("s1", Unit(0))], [odd]));
    }

    [Fact]
    public void ApplyNames_RenamesOnlyDefaultComputerSpeakers_AndNeverTouchesSegmentsOrTheMic()
    {
        var transcript = BuildTranscript(firstDegrees: 0, secondDegrees: 90);
        // A mic centroid must never be matched, even if one were present.
        transcript.SpeakerCentroids["you"] = Centroid(0);
        var segmentsBefore = transcript.Segments.Select(segment => (segment.Id, segment.SpeakerId, segment.Text, segment.OriginalText, segment.Start, segment.End)).ToList();

        var named = VoiceMatcher.ApplyNames(transcript, [Voice("Alice", 5), Voice("You", 0)]);

        Assert.Equal(1, named);
        Assert.Equal("Alice", NameOf(transcript, "computer-1"));
        Assert.Equal("Speaker 2", NameOf(transcript, "computer-2"));
        Assert.Equal("You", NameOf(transcript, "you"));
        Assert.Equal(
            segmentsBefore,
            transcript.Segments.Select(segment => (segment.Id, segment.SpeakerId, segment.Text, segment.OriginalText, segment.Start, segment.End)).ToList());
    }

    [Fact]
    public void ApplyNames_KeepsARealNameTheUserChose_AndDoesNotReuseItsVoiceTwice()
    {
        var transcript = BuildTranscript(firstDegrees: 0, secondDegrees: 0);
        transcript.Speakers.Single(speaker => speaker.Id == "computer-1").Name = "alice";

        var named = VoiceMatcher.ApplyNames(transcript, [Voice("Alice", 0)]);

        Assert.Equal(0, named);
        Assert.Equal("alice", NameOf(transcript, "computer-1"));
        Assert.Equal("Speaker 2", NameOf(transcript, "computer-2"));
    }

    [Fact]
    public void ApplyNames_DoesNothingWithoutCentroids()
    {
        var transcript = BuildTranscript();
        transcript.SpeakerCentroids.Clear();

        Assert.Equal(0, VoiceMatcher.ApplyNames(transcript, [Voice("Alice", 0)]));
        Assert.Equal("Speaker 1", NameOf(transcript, "computer-1"));
    }

    [Fact]
    public async Task CentroidsAreNeverWrittenToTranscriptJson()
    {
        using var directory = new TemporaryDirectory();
        var transcript = BuildTranscript();

        await new TranscriptRepository().SaveAsync(directory.Path, transcript);

        var json = await File.ReadAllTextAsync(Path.Combine(directory.Path, "transcript.json"));
        Assert.DoesNotContain("centroid", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("embedding", json, StringComparison.OrdinalIgnoreCase);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(2, document.RootElement.GetProperty("schemaVersion").GetInt32());
        var reloaded = await new TranscriptRepository().TryLoadAsync(directory.Path);
        Assert.Empty(reloaded!.SpeakerCentroids);
    }

    // ---- the job runner and re-identification -------------------------------------------------

    private static RecordingCatalogItem CatalogItem(string directory) => new(
        directory,
        new RecordingMetadata
        {
            Id = "rec",
            CreatedAt = DateTimeOffset.Now,
            State = RecordingState.Completed,
            DurationMs = 10_000,
            MixFile = "mix.wav",
            Microphone = new MicrophoneMetadata { Enabled = true, File = "mic.wav" },
            ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.System, File = "computer.wav" },
        });

    [Fact]
    public async Task JobRunner_NamesSpeakersFromRememberedVoices_BeforeSaving()
    {
        using var directory = new TemporaryDirectory();
        using var store = NewStore(directory);
        await store.RememberAsync("Alice", Centroid(3));
        var engine = new ScriptedTranscriptionEngine(BuildTranscript(firstDegrees: 0, secondDegrees: 90));
        var repository = new TranscriptRepository();
        var runner = new TranscriptionJobRunner(engine, repository, new StubSpeakerModelManager(), new StubSpeechModelManager(), store);
        var recordingDirectory = Path.Combine(directory.Path, "rec");
        Directory.CreateDirectory(recordingDirectory);

        var result = await runner.RunAsync(
            CatalogItem(recordingDirectory),
            new TranscriptionJobOptions(TranscriptionModel.SmallEn, "en", IdentifySpeakers: true),
            progress: null,
            CancellationToken.None);

        Assert.Equal("Alice", NameOf(result.Transcript, "computer-1"));
        Assert.Equal("Speaker 2", NameOf(result.Transcript, "computer-2"));
        Assert.Equal("You", NameOf(result.Transcript, "you"));
        var saved = await repository.TryLoadAsync(recordingDirectory);
        Assert.Equal("Alice", NameOf(saved!, "computer-1"));
        Assert.Equal(["you", "computer-1", "computer-2"], saved!.Segments.Select(segment => segment.SpeakerId));
    }

    [Fact]
    public async Task JobRunner_WithoutAStore_LeavesDefaultNames()
    {
        using var directory = new TemporaryDirectory();
        var engine = new ScriptedTranscriptionEngine(BuildTranscript());
        var runner = new TranscriptionJobRunner(engine, new TranscriptRepository(), new StubSpeakerModelManager(), new StubSpeechModelManager());
        var recordingDirectory = Path.Combine(directory.Path, "rec");
        Directory.CreateDirectory(recordingDirectory);

        var result = await runner.RunAsync(
            CatalogItem(recordingDirectory),
            new TranscriptionJobOptions(TranscriptionModel.SmallEn, "en", IdentifySpeakers: true),
            progress: null,
            CancellationToken.None);

        Assert.Equal("Speaker 1", NameOf(result.Transcript, "computer-1"));
    }

    private static Transcript ReidentifyInput()
    {
        var transcript = BuildTranscript();
        transcript.SpeakerCentroids.Clear();
        return transcript;
    }

    [Fact]
    public async Task Reidentify_AttachesFreshCentroids_AndNamesFromRememberedVoices()
    {
        using var directory = new TemporaryDirectory();
        using var store = NewStore(directory);
        await store.RememberAsync("Alice", Centroid(2));
        var diarizer = new StubSpeakerDiarizer();
        diarizer.Enqueue([new SpeakerSpan(S(0), S(4.5), 0), new SpeakerSpan(S(4.5), S(10), 1)]);
        diarizer.Centroids[0] = Centroid(0);
        diarizer.Centroids[1] = Centroid(90);
        var reidentifier = new SpeakerReidentifier(
            new TestPreprocessor(),
            diarizer,
            new StubSpeakerModelManager(),
            new WhisperAccelerationManager(new AppDataPaths(directory.Path)),
            new RecordingStateMachine(),
            NullLogger<SpeakerReidentifier>.Instance,
            store);

        var result = await reidentifier.ReidentifyAsync(new SpeakerReidentificationRequest(
            ReidentifyInput(),
            directory.Path,
            Path.Combine(directory.Path, "computer.wav"),
            TranscriptSource.Computer,
            ExpectedSpeakerCount: 0,
            MatchThreshold: 0.8,
            ThreadCount: 0));

        Assert.Equal("Alice", NameOf(result, "computer-1"));
        Assert.Equal("Speaker 2", NameOf(result, "computer-2"));
        Assert.Equal("You", NameOf(result, "you"));
        Assert.Equal(["computer-1", "computer-2"], result.SpeakerCentroids.Keys.Order());
        Assert.Equal(["you", "computer-1", "computer-2"], result.Segments.Select(segment => segment.SpeakerId));
    }

    private sealed class TestPreprocessor : IAudioPreprocessor
    {
        public async Task<PreprocessedAudio> PrepareAsync(string sourcePath, string recordingDirectory, string sourceName, CancellationToken cancellationToken = default)
        {
            var path = Path.Combine(recordingDirectory, $"{sourceName}-test.wav");
            await File.WriteAllBytesAsync(path, [0], cancellationToken);
            return new PreprocessedAudio(path, TimeSpan.FromSeconds(10));
        }
    }

    // ---- "Remember this voice" -----------------------------------------------------------------

    private sealed class RecordingExtractor : ISpeakerVoiceExtractor
    {
        public List<IReadOnlyList<VoiceTimeRange>> Calls { get; } = [];

        public SpeakerVoiceCentroid? Result { get; set; } = new(Unit(45), 12);

        public Task<SpeakerVoiceCentroid?> ExtractAsync(string wav16kMonoPath, IReadOnlyList<VoiceTimeRange> ranges, CancellationToken cancellationToken = default)
        {
            Calls.Add(ranges);
            return Task.FromResult(Result);
        }
    }

    private sealed class RememberFixture : IDisposable
    {
        public RememberFixture()
        {
            Directory = new TemporaryDirectory();
            Store = NewStore(Directory);
            Extractor = new RecordingExtractor();
            State = new RecordingStateMachine();
            Models = new StubSpeakerModelManager();
            Service = new VoiceRememberService(new TestPreprocessor(), Extractor, Store, Models, State, NullLogger<VoiceRememberService>.Instance);
        }

        public TemporaryDirectory Directory { get; }

        public JsonVoiceprintStore Store { get; }

        public RecordingExtractor Extractor { get; }

        public RecordingStateMachine State { get; }

        public StubSpeakerModelManager Models { get; }

        public VoiceRememberService Service { get; }

        public VoiceRememberRequest Request(Transcript transcript, string speakerId, bool useCached) =>
            new(transcript, speakerId, Directory.Path, Path.Combine(Directory.Path, "computer.wav"), useCached);

        public void Dispose()
        {
            Store.Dispose();
            Directory.Dispose();
        }
    }

    [Fact]
    public async Task Remember_UsesTheCachedCentroid_WhenAllowed_WithoutRunningTheExtractor()
    {
        using var fixture = new RememberFixture();
        var transcript = BuildTranscript(firstDegrees: 20);
        transcript.Speakers.Single(speaker => speaker.Id == "computer-1").Name = "Alice";

        var voice = await fixture.Service.RememberAsync(fixture.Request(transcript, "computer-1", useCached: true));

        Assert.Equal("Alice", voice.Name);
        Assert.Equal(Unit(20), voice.Embedding);
        Assert.Empty(fixture.Extractor.Calls);
        Assert.Single(await fixture.Store.ListAsync());
    }

    [Fact]
    public async Task Remember_WithoutACachedCentroid_FingerprintsTheSpeakersSegmentRanges()
    {
        using var fixture = new RememberFixture();
        var transcript = ReidentifyInput();
        transcript.Speakers.Single(speaker => speaker.Id == "computer-1").Name = "Alice";

        var voice = await fixture.Service.RememberAsync(fixture.Request(transcript, "computer-1", useCached: true));

        var ranges = Assert.Single(fixture.Extractor.Calls);
        Assert.Equal([new VoiceTimeRange(S(2), S(4))], ranges);
        Assert.Equal(Unit(45), voice.Embedding);
        Assert.Equal(12, voice.SampleSeconds);
    }

    [Fact]
    public async Task Remember_RefusesDefaultNamesTheMicrophoneAndRecording()
    {
        using var fixture = new RememberFixture();
        var transcript = BuildTranscript();

        // Still "Speaker 1".
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.RememberAsync(fixture.Request(transcript, "computer-1", true)));
        // The microphone is "You", never remembered, even when renamed.
        transcript.Speakers.Single(speaker => speaker.Id == "you").Name = "Jeff";
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.RememberAsync(fixture.Request(transcript, "you", true)));
        // While recording.
        transcript.Speakers.Single(speaker => speaker.Id == "computer-1").Name = "Alice";
        fixture.State.TransitionTo(RecordingState.Preparing);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.RememberAsync(fixture.Request(transcript, "computer-1", true)));

        Assert.Empty(await fixture.Store.ListAsync());
        Assert.Empty(fixture.Extractor.Calls);
    }

    [Fact]
    public async Task Remember_ReportsTooLittleSpeech()
    {
        using var fixture = new RememberFixture();
        fixture.Extractor.Result = null;
        var transcript = ReidentifyInput();
        transcript.Speakers.Single(speaker => speaker.Id == "computer-1").Name = "Alice";

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.RememberAsync(fixture.Request(transcript, "computer-1", false)));
        Assert.Empty(await fixture.Store.ListAsync());
    }

    private static TranscriptionViewModel NewTranscriptionViewModel(TemporaryDirectory directory, IVoiceRememberService? remember) => new(
        new StubModelManager(),
        new StubTranscriptionEngine(),
        new TranscriptRepository(),
        new TranscriptExporter(),
        new FakePlaybackService(),
        new FakeDesktopDialogService(),
        new FakeClipboardService(),
        new WhisperAccelerationManager(new AppDataPaths(directory.Path)),
        new StubSpeakerModelManager(),
        new StubSpeechModelManager(),
        new StubSpeakerReidentifier(),
        NullLogger<TranscriptionViewModel>.Instance,
        jobRunner: null,
        voiceRememberService: remember);

    [Fact]
    public async Task ViewModel_RememberIsDisabledForDefaultNames_AndEnabledOnceNamed()
    {
        using var fixture = new RememberFixture();
        using var viewModel = NewTranscriptionViewModel(fixture.Directory, fixture.Service);
        viewModel.Transcript = BuildTranscript();
        var speaker = viewModel.Speakers.Single(item => item.Id == "computer-1");
        var mic = viewModel.Speakers.Single(item => item.Id == "you");

        Assert.False(viewModel.RememberVoiceCommand.CanExecute(speaker), "a default 'Speaker N' name cannot be remembered");
        Assert.False(speaker.IsMicrophone);
        Assert.True(speaker.CanRemember);
        Assert.False(mic.CanRemember);
        Assert.False(viewModel.RememberVoiceCommand.CanExecute(mic));

        speaker.Name = "Alice";
        Assert.True(viewModel.RememberVoiceCommand.CanExecute(speaker));

        speaker.Name = "speaker 3";
        Assert.False(viewModel.RememberVoiceCommand.CanExecute(speaker));

        speaker.Name = "Alice";
        viewModel.IsCaptureActive = true;
        Assert.False(viewModel.RememberVoiceCommand.CanExecute(speaker), "never while recording");
        viewModel.IsCaptureActive = false;

        await viewModel.RememberVoiceCommand.ExecuteAsync(speaker);

        var voice = Assert.Single(await fixture.Store.ListAsync());
        Assert.Equal("Alice", voice.Name);
        Assert.Empty(fixture.Extractor.Calls);
        Assert.False(viewModel.IsRememberingVoice);
        Assert.Contains("Alice", viewModel.StatusMessage);
        Assert.Equal("Alice", speaker.Name);
    }

    [Fact]
    public async Task ViewModel_AfterAManualReassignment_DoesNotTrustTheCachedCentroid()
    {
        using var fixture = new RememberFixture();
        using var viewModel = NewTranscriptionViewModel(fixture.Directory, fixture.Service);
        viewModel.Transcript = BuildTranscript(firstDegrees: 20);
        var speaker = viewModel.Speakers.Single(item => item.Id == "computer-1");
        speaker.Name = "Alice";
        viewModel.Segments.Single(segment => segment.Id == "b").SpeakerId = "computer-1";

        await viewModel.RememberVoiceCommand.ExecuteAsync(speaker);

        // No recording is open, so there is no track to fingerprint: the cache was (rightly) not used.
        Assert.Empty(await fixture.Store.ListAsync());
        Assert.NotNull(viewModel.ErrorMessage);
    }

    [Fact]
    public void ViewModel_WithoutAVoiceService_OffersNoRemember()
    {
        using var directory = new TemporaryDirectory();
        using var viewModel = NewTranscriptionViewModel(directory, remember: null);
        viewModel.Transcript = BuildTranscript();
        var speaker = viewModel.Speakers.Single(item => item.Id == "computer-1");
        speaker.Name = "Alice";

        Assert.False(viewModel.RememberVoiceCommand.CanExecute(speaker));
    }

    // ---- Settings, Voices ----------------------------------------------------------------------

    [Fact]
    public async Task SettingsVoices_ListsRenamesAndDeletesWithConfirmation()
    {
        using var directory = new TemporaryDirectory();
        using var store = NewStore(directory);
        await store.RememberAsync("Alice", Centroid(0, 90));
        var bob = await store.RememberAsync("Bob", Centroid(90, 20));
        var dialogs = new FakeDesktopDialogService();
        var voices = new VoicesSettingsViewModel(store, dialogs, NullLogger.Instance);

        await voices.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(["Alice", "Bob"], voices.Items.Select(item => item.Name));
        Assert.Equal("2 min of speech", voices.Items[0].SampleLabel);
        Assert.Equal("20 sec of speech", voices.Items[1].SampleLabel);
        Assert.False(voices.HasNoVoices);
        Assert.Contains("this PC", voices.Explanation, StringComparison.Ordinal);
        Assert.Contains("no audio", voices.Explanation, StringComparison.OrdinalIgnoreCase);

        var item = voices.Items[1];
        voices.BeginRenameCommand.Execute(item);
        Assert.True(item.IsEditing);
        item.EditText = "alice";
        await voices.CommitRenameCommand.ExecuteAsync(item);
        Assert.Contains("already called", voices.Message);
        Assert.Equal(["Alice", "Bob"], (await store.ListAsync()).Select(voice => voice.Name));

        item.EditText = "Robert";
        await voices.CommitRenameCommand.ExecuteAsync(item);
        Assert.Equal(["Alice", "Robert"], voices.Items.Select(row => row.Name));
        Assert.Equal(bob.Id, voices.Items[1].Id);

        dialogs.ConfirmDeleteResult = false;
        await voices.DeleteCommand.ExecuteAsync(voices.Items[1]);
        Assert.Equal("Robert", dialogs.LastConfirmDeleteVoice);
        Assert.Equal(2, (await store.ListAsync()).Count);

        dialogs.ConfirmDeleteResult = true;
        await voices.DeleteCommand.ExecuteAsync(voices.Items[1]);
        Assert.Equal(["Alice"], voices.Items.Select(row => row.Name));
        Assert.Equal(["Alice"], (await store.ListAsync()).Select(voice => voice.Name));
    }

    [Fact]
    public async Task SettingsVoices_EmptyStoreShowsNoVoices()
    {
        using var directory = new TemporaryDirectory();
        using var store = NewStore(directory);
        var voices = new VoicesSettingsViewModel(store, new FakeDesktopDialogService(), NullLogger.Instance);

        await voices.RefreshCommand.ExecuteAsync(null);

        Assert.True(voices.HasNoVoices);
    }

    [Fact]
    public void SettingsVoices_SectionHasTitleAndText()
    {
        Assert.Equal("Voices", SettingsText.Title(SettingsSection.Voices));
        Assert.False(string.IsNullOrWhiteSpace(SettingsText.Description(SettingsSection.Voices)));
        Assert.False(string.IsNullOrWhiteSpace(SettingsText.FooterNote(SettingsSection.Voices)));
    }
}
