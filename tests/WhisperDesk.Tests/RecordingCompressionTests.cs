using Microsoft.Extensions.Logging.Abstractions;
using NAudio.Wave;
using WhisperDesk.Audio.Compression;
using WhisperDesk.Audio.Waveform;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Settings;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;

namespace WhisperDesk.Tests;

/// <summary>Stage 3 (docs/next-features-plan.md): lossless FLAC compression of recordings older than N days.</summary>
public sealed class RecordingCompressionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private static RecordingMetadata Metadata(
        int ageDays,
        RecordingState state = RecordingState.Completed,
        string? mic = "mic.wav",
        string? computer = "computer.wav",
        string? mix = "mix.wav") =>
        new()
        {
            Id = Guid.NewGuid().ToString("N"),
            CreatedAt = Now.AddDays(-ageDays),
            State = state,
            Microphone = new MicrophoneMetadata { Enabled = mic is not null, File = mic },
            ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.System, File = computer },
            MixFile = mix,
        };

    // ---- selection policy ----------------------------------------------------------------------------

    [Fact]
    public void Policy_SelectsAllThreeTracksOfAnOldCompletedRecording()
    {
        var targets = RecordingCompressionPolicy.SelectTargets(Metadata(ageDays: 20), Now, 14);

        Assert.Equal(
            [("mic.wav", CompressionTrack.Microphone), ("computer.wav", CompressionTrack.Computer), ("mix.wav", CompressionTrack.Mix)],
            targets.Select(target => (target.WavFileName, target.Track)));
        Assert.Equal("mix.flac", targets[2].FlacFileName);
    }

    [Theory]
    [InlineData(13, false)]
    [InlineData(14, false)] // exactly N days old is not yet "older than N days"
    [InlineData(15, true)]
    public void Policy_AgeThresholdIsStrict(int ageDays, bool selected) =>
        Assert.Equal(selected, RecordingCompressionPolicy.SelectTargets(Metadata(ageDays), Now, 14).Count > 0);

    [Fact]
    public void Policy_NeverUsesAnOutOfRangeDayCount()
    {
        Assert.Equal(1, RecordingCompressionPolicy.ClampDays(0));
        Assert.Equal(1, RecordingCompressionPolicy.ClampDays(-5));
        Assert.Equal(365, RecordingCompressionPolicy.ClampDays(10_000));

        // 0 days behaves as 1 day: a two-day-old recording qualifies, a half-day-old one does not.
        Assert.NotEmpty(RecordingCompressionPolicy.SelectTargets(Metadata(ageDays: 2), Now, 0));
        var halfDay = Metadata(ageDays: 0);
        Assert.Empty(RecordingCompressionPolicy.SelectTargets(halfDay, Now.AddHours(12), 0));
    }

    [Theory]
    [InlineData(RecordingState.Idle)]
    [InlineData(RecordingState.Preparing)]
    [InlineData(RecordingState.Recording)]
    [InlineData(RecordingState.Stopping)]
    [InlineData(RecordingState.Error)]
    public void Policy_OnlyCompletedRecordingsQualify(RecordingState state) =>
        Assert.Empty(RecordingCompressionPolicy.SelectTargets(Metadata(ageDays: 60, state), Now, 14));

    [Fact]
    public void Policy_SkipsFilesThatAreAlreadyFlacOrMissing()
    {
        var metadata = Metadata(ageDays: 60, mic: "mic.flac", computer: null, mix: "mix.wav");

        var targets = RecordingCompressionPolicy.SelectTargets(metadata, Now, 14);

        Assert.Equal(["mix.wav"], targets.Select(target => target.WavFileName));
        Assert.Empty(RecordingCompressionPolicy.SelectTargets(Metadata(60, mic: "mic.flac", computer: "computer.flac", mix: "mix.flac"), Now, 14));
    }

    [Fact]
    public void Policy_FollowsTheMetadataNamesNotTheDefaults()
    {
        var targets = RecordingCompressionPolicy.SelectTargets(Metadata(60, mic: "microphone-2.WAV", computer: null, mix: "final.wav"), Now, 14);

        Assert.Equal(["microphone-2.WAV", "final.wav"], targets.Select(target => target.WavFileName));
    }

    [Fact]
    public void Policy_RejectsNamesWithADirectoryPart()
    {
        Assert.Empty(RecordingCompressionPolicy.SelectTargets(Metadata(60, mic: "..\\mic.wav", computer: "sub/computer.wav", mix: "C:\\x\\mix.wav"), Now, 14));
    }

    [Fact]
    public void Policy_NeverTouchesTheImportedOriginal()
    {
        var imported = Metadata(60, mic: null, computer: null, mix: "mix.wav");
        imported.ImportedAudio = new ImportedAudioMetadata { OriginalFileName = "call.wav", ManagedFile = "import.wav", Extension = ".wav" };
        Assert.Equal(["mix.wav"], RecordingCompressionPolicy.SelectTargets(imported, Now, 14).Select(target => target.WavFileName));

        var collision = Metadata(60, mic: null, computer: null, mix: "import.wav");
        collision.ImportedAudio = new ImportedAudioMetadata { OriginalFileName = "call.wav", ManagedFile = "import.wav", Extension = ".wav" };
        Assert.Empty(RecordingCompressionPolicy.SelectTargets(collision, Now, 14));
    }

    [Fact]
    public void Settings_DefaultToOnAndFourteenDays()
    {
        var settings = new ApplicationSettings();

        Assert.True(settings.CompressOldRecordings);
        Assert.Equal(14, settings.CompressAfterDays);
    }

    [Fact]
    public void RunResult_DescribesTheOutcomeInPlainWords()
    {
        Assert.Equal("FLAC encoder not available on this PC.", CompressionRunResult.EncoderUnavailable.Describe());
        Assert.Equal(
            "Compressed 3 recordings, saved 1.2 GB.",
            new CompressionRunResult(3, 7, 0, (long)(1.2 * 1024 * 1024 * 1024), true, false).Describe());
        Assert.Equal("Compressed 1 recording, saved 512.0 MB.", new CompressionRunResult(1, 2, 0, 512L * 1024 * 1024, true, false).Describe());
        Assert.Equal("No recordings needed compressing.", new CompressionRunResult(0, 0, 0, 0, true, false).Describe());
        Assert.Contains("1 file could not be compressed and was left as WAV.", new CompressionRunResult(0, 0, 1, 0, true, false).Describe(), StringComparison.Ordinal);
    }

    // ---- the workflow --------------------------------------------------------------------------------

    private sealed class Library : IDisposable
    {
        private readonly TemporaryDirectory temporary = new();

        public Library()
        {
            Storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        }

        public RecordingStorage Storage { get; }

        public async Task<(RecordingPaths Paths, RecordingMetadata Metadata)> AddAsync(
            int ageDays,
            RecordingState state = RecordingState.Completed,
            string? mic = "mic.wav",
            string? computer = "computer.wav",
            string? mix = "mix.wav",
            int frames = 4_800)
        {
            var createdAt = DateTimeOffset.UtcNow.AddDays(-ageDays);
            var paths = await Storage.CreateSessionAsync(createdAt);
            var metadata = new RecordingMetadata
            {
                Id = paths.Id,
                CreatedAt = createdAt,
                State = state,
                DurationMs = 100,
                Microphone = new MicrophoneMetadata { Enabled = mic is not null, File = mic },
                ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.System, File = computer },
                MixFile = mix,
            };
            foreach (var name in new[] { mic, computer, mix }.OfType<string>().Where(name => name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)))
            {
                WriteWav(Path.Combine(paths.DirectoryPath, name), frames);
            }

            await Storage.SaveMetadataAsync(paths, metadata);
            return (paths, metadata);
        }

        public async Task<RecordingMetadata> ReloadAsync(RecordingPaths paths) =>
            (await Storage.TryLoadMetadataAsync(paths.MetadataFile))!;

        public void Dispose() => temporary.Dispose();
    }

    private static void WriteWav(string path, int frames, Func<int, float>? sample = null)
    {
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(48_000, 2));
        var data = new float[frames * 2];
        for (var frame = 0; frame < frames; frame++)
        {
            var value = sample?.Invoke(frame) ?? (0.5f * MathF.Sin(frame * 0.05f));
            data[frame * 2] = value;
            data[(frame * 2) + 1] = -value;
        }

        writer.WriteSamples(data, 0, data.Length);
    }

    private sealed class FakeGate : ICompressionActivityGate
    {
        public volatile bool Idle = true;

        public volatile string? OpenId;

        public bool IsIdle => Idle;

        public string? OpenRecordingId => OpenId;
    }

    private sealed class FakeCodec : IFlacCodec
    {
        public bool Available { get; set; } = true;

        public Action<string, string, CancellationToken>? OnEncode { get; set; }

        public Action<string, string, CancellationToken>? OnVerify { get; set; }

        public List<string> Encoded { get; } = [];

        public bool IsAvailable => Available;

        public void Encode(string wavPath, string flacPath, CancellationToken cancellationToken)
        {
            lock (Encoded)
            {
                Encoded.Add(Path.GetFileName(wavPath));
            }

            if (OnEncode is not null)
            {
                OnEncode(wavPath, flacPath, cancellationToken);
                return;
            }

            // A stand-in "FLAC": a quarter of the WAV's bytes.
            File.WriteAllBytes(flacPath, new byte[new FileInfo(wavPath).Length / 4]);
        }

        public void Verify(string wavPath, string flacPath, CancellationToken cancellationToken) =>
            OnVerify?.Invoke(wavPath, flacPath, cancellationToken);
    }

    private static RecordingCompressionService CreateService(Library library, IFlacCodec codec) =>
        new(library.Storage, codec, NullLogger<RecordingCompressionService>.Instance, gatePollInterval: TimeSpan.FromMilliseconds(20));

    [Fact]
    public async Task Run_CompressesAnOldRecording_UpdatesMetadataThenDeletesTheWavs()
    {
        using var library = new Library();
        var (paths, _) = await library.AddAsync(ageDays: 30);
        var codec = new FakeCodec();
        using var service = CreateService(library, codec);
        var changes = new List<RecordingFilesChangedEventArgs>();
        service.RecordingFilesChanged += (_, e) => changes.Add(e);

        var result = await service.RunAsync(14, new FakeGate(), CancellationToken.None);

        Assert.Equal(1, result.RecordingsCompressed);
        Assert.Equal(3, result.FilesCompressed);
        Assert.Equal(0, result.FilesFailed);
        Assert.True(result.BytesSaved > 0);
        Assert.False(result.Interrupted);
        var metadata = await library.ReloadAsync(paths);
        Assert.Equal("mic.flac", metadata.Microphone.File);
        Assert.Equal("computer.flac", metadata.ComputerAudio.File);
        Assert.Equal("mix.flac", metadata.MixFile);
        Assert.Equal(RecordingState.Completed, metadata.State);
        foreach (var stem in new[] { "mic", "computer", "mix" })
        {
            Assert.True(File.Exists(Path.Combine(paths.DirectoryPath, stem + ".flac")));
            Assert.False(File.Exists(Path.Combine(paths.DirectoryPath, stem + ".wav")));
        }

        Assert.Empty(Directory.GetFiles(paths.DirectoryPath, "*.part*"));
        Assert.Equal(3, changes.Count);
        Assert.All(changes, change => Assert.Equal(paths.Id, change.RecordingId));
        Assert.Equal("mix.flac", changes.Single(change => change.MixFile is not null).MixFile);

        // The library still lists it (its mix resolves through the metadata), and recovery never sees it.
        Assert.Single(await library.Storage.GetHistoryAsync());
        Assert.Empty(await library.Storage.GetInterruptedAsync());
    }

    [Fact]
    public async Task Run_LeavesRecentOrUnfinishedRecordingsAlone()
    {
        using var library = new Library();
        var (recent, _) = await library.AddAsync(ageDays: 3);
        var (errored, _) = await library.AddAsync(ageDays: 60, state: RecordingState.Error);
        var (recording, _) = await library.AddAsync(ageDays: 60, state: RecordingState.Recording);
        var codec = new FakeCodec();
        using var service = CreateService(library, codec);

        var result = await service.RunAsync(14, new FakeGate(), CancellationToken.None);

        Assert.Equal(0, result.FilesCompressed);
        Assert.Empty(codec.Encoded);
        foreach (var paths in new[] { recent, errored, recording })
        {
            Assert.True(File.Exists(paths.MixFile));
        }
    }

    [Fact]
    public async Task Run_DoesNotTouchTheImportedOriginal_ButCompressesItsMix()
    {
        using var library = new Library();
        var (paths, metadata) = await library.AddAsync(ageDays: 40, mic: null, computer: null, mix: "mix.wav");
        metadata.ImportedAudio = new ImportedAudioMetadata { OriginalFileName = "call.wav", ManagedFile = "import.wav", Extension = ".wav" };
        WriteWav(Path.Combine(paths.DirectoryPath, "import.wav"), 4_800);
        await library.Storage.SaveMetadataAsync(paths, metadata);
        var codec = new FakeCodec();
        using var service = CreateService(library, codec);

        await service.RunAsync(14, new FakeGate(), CancellationToken.None);

        Assert.Equal(["mix.wav"], codec.Encoded);
        Assert.True(File.Exists(Path.Combine(paths.DirectoryPath, "import.wav")));
        Assert.Equal("mix.flac", (await library.ReloadAsync(paths)).MixFile);
    }

    [Fact]
    public async Task Run_SkipsAlreadyCompressedFiles()
    {
        using var library = new Library();
        var (paths, _) = await library.AddAsync(ageDays: 30, mic: "mic.flac", computer: "computer.flac", mix: "mix.wav");
        File.WriteAllBytes(Path.Combine(paths.DirectoryPath, "mic.flac"), [1]);
        File.WriteAllBytes(Path.Combine(paths.DirectoryPath, "computer.flac"), [1]);
        var codec = new FakeCodec();
        using var service = CreateService(library, codec);

        var result = await service.RunAsync(14, new FakeGate(), CancellationToken.None);

        Assert.Equal(["mix.wav"], codec.Encoded);
        Assert.Equal(1, result.FilesCompressed);
        var metadata = await library.ReloadAsync(paths);
        Assert.Equal("mic.flac", metadata.Microphone.File);
        Assert.Equal("mix.flac", metadata.MixFile);
    }

    [Fact]
    public async Task Run_AFailingEncoderLeavesWavAndMetadataIntact_AndTheRunContinues()
    {
        using var library = new Library();
        var (paths, _) = await library.AddAsync(ageDays: 30);
        var codec = new FakeCodec
        {
            OnEncode = (wav, flac, _) =>
            {
                File.WriteAllBytes(flac, [1, 2, 3]); // a half-written output is left behind
                if (Path.GetFileName(wav) == "mic.wav")
                {
                    throw new IOException("the encoder failed");
                }
            },
        };
        using var service = CreateService(library, codec);

        var result = await service.RunAsync(14, new FakeGate(), CancellationToken.None);

        Assert.Equal(1, result.FilesFailed);
        Assert.Equal(2, result.FilesCompressed);
        var metadata = await library.ReloadAsync(paths);
        Assert.Equal("mic.wav", metadata.Microphone.File);
        Assert.True(File.Exists(Path.Combine(paths.DirectoryPath, "mic.wav")));
        Assert.False(File.Exists(Path.Combine(paths.DirectoryPath, "mic.flac")));
        Assert.Empty(Directory.GetFiles(paths.DirectoryPath, "*.part*"));
        Assert.Equal("computer.flac", metadata.ComputerAudio.File);
        Assert.Equal("mix.flac", metadata.MixFile);
    }

    [Theory]
    [InlineData("frames")]
    [InlineData("format")]
    public async Task Run_AFailedVerificationKeepsTheWav(string reason)
    {
        using var library = new Library();
        var (paths, _) = await library.AddAsync(ageDays: 30);
        var codec = new FakeCodec
        {
            OnVerify = (_, _, _) => throw new InvalidDataException(reason == "frames" ? "different frame count" : "different sample rate"),
        };
        using var service = CreateService(library, codec);

        var result = await service.RunAsync(14, new FakeGate(), CancellationToken.None);

        Assert.Equal(3, result.FilesFailed);
        Assert.Equal(0, result.FilesCompressed);
        var metadata = await library.ReloadAsync(paths);
        Assert.Equal(("mic.wav", "computer.wav", "mix.wav"), (metadata.Microphone.File, metadata.ComputerAudio.File, metadata.MixFile));
        Assert.Equal(3, Directory.GetFiles(paths.DirectoryPath, "*.wav").Length);
        Assert.Empty(Directory.GetFiles(paths.DirectoryPath, "*.flac"));
        Assert.Empty(Directory.GetFiles(paths.DirectoryPath, "*.part*"));
    }

    [Fact]
    public async Task Run_RemovesStrayPartFiles_AndALeftoverWavBesideTheFlacTheMetadataNames()
    {
        using var library = new Library();
        // A crash after the metadata moved to FLAC but before the WAV was deleted.
        var (paths, _) = await library.AddAsync(ageDays: 3, mic: "mic.flac", computer: null, mix: "mix.flac");
        File.WriteAllBytes(Path.Combine(paths.DirectoryPath, "mic.flac"), [1]);
        File.WriteAllBytes(Path.Combine(paths.DirectoryPath, "mix.flac"), [1]);
        WriteWav(Path.Combine(paths.DirectoryPath, "mic.wav"), 100);
        File.WriteAllBytes(Path.Combine(paths.DirectoryPath, "mix.part.flac"), [9]);
        using var service = CreateService(library, new FakeCodec());

        await service.RunAsync(14, new FakeGate(), CancellationToken.None);

        Assert.False(File.Exists(Path.Combine(paths.DirectoryPath, "mic.wav")));
        Assert.True(File.Exists(Path.Combine(paths.DirectoryPath, "mic.flac")));
        Assert.False(File.Exists(Path.Combine(paths.DirectoryPath, "mix.part.flac")));
        Assert.True(File.Exists(Path.Combine(paths.DirectoryPath, "mix.flac")));
    }

    [Fact]
    public async Task Run_AStaleFlacBesideAnAuthoritativeWav_IsReplacedNotTrusted()
    {
        using var library = new Library();
        var (paths, _) = await library.AddAsync(ageDays: 30, computer: null);
        // A crash after the rename but before the metadata save left a FLAC the metadata does not name.
        File.WriteAllBytes(Path.Combine(paths.DirectoryPath, "mic.flac"), [7, 7, 7]);
        var codec = new FakeCodec();
        using var service = CreateService(library, codec);

        await service.RunAsync(14, new FakeGate(), CancellationToken.None);

        Assert.Contains("mic.wav", codec.Encoded);
        Assert.True(new FileInfo(Path.Combine(paths.DirectoryPath, "mic.flac")).Length > 3);
        Assert.Equal("mic.flac", (await library.ReloadAsync(paths)).Microphone.File);
    }

    [Fact]
    public async Task Run_WhenTheMetadataChangedMidEncode_KeepsTheWavAndDiscardsTheFlac()
    {
        using var library = new Library();
        var (paths, _) = await library.AddAsync(ageDays: 30, computer: null);
        var codec = new FakeCodec
        {
            OnVerify = (wav, _, _) =>
            {
                if (Path.GetFileName(wav) != "mic.wav")
                {
                    return;
                }

                var changed = library.ReloadAsync(paths).GetAwaiter().GetResult();
                changed.Microphone.File = "other.wav";
                library.Storage.SaveMetadataAsync(paths, changed, CancellationToken.None).GetAwaiter().GetResult();
            },
        };
        using var service = CreateService(library, codec);

        var result = await service.RunAsync(14, new FakeGate(), CancellationToken.None);

        Assert.Equal(1, result.FilesFailed);
        Assert.True(File.Exists(Path.Combine(paths.DirectoryPath, "mic.wav")));
        Assert.False(File.Exists(Path.Combine(paths.DirectoryPath, "mic.flac")));
    }

    [Fact]
    public async Task Run_WithoutAnEncoder_DoesNothingAndSaysSo()
    {
        using var library = new Library();
        var (paths, _) = await library.AddAsync(ageDays: 30);
        var codec = new FakeCodec { Available = false };
        using var service = CreateService(library, codec);

        var result = await service.RunAsync(14, new FakeGate(), CancellationToken.None);

        Assert.False(result.EncoderAvailable);
        Assert.Equal("FLAC encoder not available on this PC.", result.Describe());
        Assert.Empty(codec.Encoded);
        Assert.True(File.Exists(paths.MixFile));
    }

    [Fact]
    public async Task Run_WhenNotIdleAtTheStart_DoesNothing()
    {
        using var library = new Library();
        var (paths, _) = await library.AddAsync(ageDays: 30);
        var codec = new FakeCodec();
        using var service = CreateService(library, codec);

        var result = await service.RunAsync(14, new FakeGate { Idle = false }, CancellationToken.None);

        Assert.True(result.Interrupted);
        Assert.Empty(codec.Encoded);
        Assert.True(File.Exists(paths.MixFile));
    }

    [Fact]
    public async Task Run_NeverCompressesTheRecordingThatIsOpen()
    {
        using var library = new Library();
        var (open, _) = await library.AddAsync(ageDays: 60);
        var (other, _) = await library.AddAsync(ageDays: 30);
        var codec = new FakeCodec();
        using var service = CreateService(library, codec);

        var result = await service.RunAsync(14, new FakeGate { OpenId = open.Id }, CancellationToken.None);

        Assert.Equal(1, result.RecordingsCompressed);
        Assert.True(File.Exists(open.MixFile));
        Assert.False(File.Exists(other.MixFile));
        Assert.Equal("mix.flac", (await library.ReloadAsync(other)).MixFile);
        Assert.Equal("mix.wav", (await library.ReloadAsync(open)).MixFile);
    }

    [Fact]
    public async Task Run_OpeningTheRecordingMidEncode_SkipsOnlyThatRecording()
    {
        using var library = new Library();
        var (first, _) = await library.AddAsync(ageDays: 60, computer: null);
        var (second, _) = await library.AddAsync(ageDays: 30, computer: null);
        var gate = new FakeGate();
        using var started = new ManualResetEventSlim();
        var codec = new FakeCodec
        {
            OnEncode = (wav, flac, token) =>
            {
                if (wav.StartsWith(first.DirectoryPath, StringComparison.OrdinalIgnoreCase))
                {
                    File.WriteAllBytes(flac, [1]);
                    gate.OpenId = first.Id;
                    started.Set();
                    token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10));
                    token.ThrowIfCancellationRequested();
                    return;
                }

                File.WriteAllBytes(flac, new byte[10]);
            },
        };
        using var service = CreateService(library, codec);

        var result = await service.RunAsync(14, gate, CancellationToken.None);

        Assert.True(started.IsSet);
        Assert.False(result.Interrupted);
        Assert.Equal(1, result.RecordingsCompressed);
        Assert.Equal("mic.wav", (await library.ReloadAsync(first)).Microphone.File);
        Assert.True(File.Exists(Path.Combine(first.DirectoryPath, "mic.wav")));
        Assert.Empty(Directory.GetFiles(first.DirectoryPath, "*.part*"));
        Assert.Equal("mic.flac", (await library.ReloadAsync(second)).Microphone.File);
    }

    [Fact]
    public async Task Run_BecomingBusyMidEncode_AbortsPromptlyAndLeavesFilesConsistent()
    {
        using var library = new Library();
        var (paths, _) = await library.AddAsync(ageDays: 30);
        var gate = new FakeGate();
        using var started = new ManualResetEventSlim();
        var codec = new FakeCodec
        {
            OnEncode = (_, flac, token) =>
            {
                File.WriteAllBytes(flac, [1, 2]);
                started.Set();
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
                token.ThrowIfCancellationRequested();
            },
        };
        using var service = CreateService(library, codec);

        var run = service.RunAsync(14, gate, CancellationToken.None);
        Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
        gate.Idle = false; // a recording starts
        var result = await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(result.Interrupted);
        Assert.Equal(0, result.FilesCompressed);
        var metadata = await library.ReloadAsync(paths);
        Assert.Equal(("mic.wav", "computer.wav", "mix.wav"), (metadata.Microphone.File, metadata.ComputerAudio.File, metadata.MixFile));
        Assert.Equal(3, Directory.GetFiles(paths.DirectoryPath, "*.wav").Length);
        Assert.Empty(Directory.GetFiles(paths.DirectoryPath, "*.part*"));
        Assert.Empty(Directory.GetFiles(paths.DirectoryPath, "*.flac"));
    }

    [Fact]
    public async Task Run_ShutdownMidEncode_ThrowsCanceledAndLeavesFilesConsistent()
    {
        using var library = new Library();
        var (paths, _) = await library.AddAsync(ageDays: 30);
        using var started = new ManualResetEventSlim();
        using var shutdown = new CancellationTokenSource();
        var codec = new FakeCodec
        {
            OnEncode = (_, flac, token) =>
            {
                File.WriteAllBytes(flac, [1]);
                started.Set();
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
                token.ThrowIfCancellationRequested();
            },
        };
        using var service = CreateService(library, codec);

        var run = service.RunAsync(14, new FakeGate(), shutdown.Token);
        Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
        await shutdown.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(3, Directory.GetFiles(paths.DirectoryPath, "*.wav").Length);
        Assert.Empty(Directory.GetFiles(paths.DirectoryPath, "*.part*"));
        Assert.Equal("mix.wav", (await library.ReloadAsync(paths)).MixFile);
    }

    // ---- the scheduler -------------------------------------------------------------------------------

    private sealed class FakeHost : ICompressionHost
    {
        public volatile bool Idle = true;

        public volatile bool Enabled = true;

        public int Days { get; set; } = 14;

        public bool IsIdle => Idle;

        public string? OpenRecordingId => null;

        public bool IsEnabled => Enabled;

        public int OlderThanDays => Days;
    }

    private sealed class FakeService : IRecordingCompressionService
    {
        private int runs;

        public event EventHandler<RecordingFilesChangedEventArgs>? RecordingFilesChanged;

        public int Runs => Volatile.Read(ref runs);

        public int LastDays { get; private set; }

        public Func<CancellationToken, Task<CompressionRunResult>> Behavior { get; set; } =
            _ => Task.FromResult(new CompressionRunResult(1, 2, 0, 2048, true, false));

        public void Raise(RecordingFilesChangedEventArgs e) => RecordingFilesChanged?.Invoke(this, e);

        public Task<CompressionRunResult> RunAsync(int olderThanDays, ICompressionActivityGate gate, CancellationToken cancellationToken)
        {
            LastDays = olderThanDays;
            Interlocked.Increment(ref runs);
            return Behavior(cancellationToken);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string because)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, because);
            await Task.Delay(10);
        }
    }

    private static RecordingCompressionScheduler CreateScheduler(FakeService service) =>
        new(service, NullLogger<RecordingCompressionScheduler>.Instance, TimeSpan.FromHours(6), TimeSpan.FromMilliseconds(20));

    [Fact]
    public async Task Scheduler_RunsAtStartupWhenIdle_ThenWaitsOutTheInterval()
    {
        var service = new FakeService();
        await using var scheduler = CreateScheduler(service);

        scheduler.Start(new FakeHost { Days = 30 });

        await WaitUntilAsync(() => service.Runs == 1, "no pass ran at startup");
        await WaitUntilAsync(() => scheduler.StatusText.StartsWith("Compressed 1 recording", StringComparison.Ordinal), "status was not published");
        await Task.Delay(150);
        Assert.Equal(1, service.Runs);
        Assert.Equal(30, service.LastDays);
    }

    [Fact]
    public async Task Scheduler_WaitsWhileBusy_AndRunsOnceIdle()
    {
        var service = new FakeService();
        var host = new FakeHost { Idle = false };
        await using var scheduler = CreateScheduler(service);

        scheduler.Start(host);
        await Task.Delay(200);
        Assert.Equal(0, service.Runs);

        host.Idle = true;
        await WaitUntilAsync(() => service.Runs == 1, "never ran after becoming idle");
    }

    [Fact]
    public async Task Scheduler_DoesNothingWhileTurnedOff_AndRunsWhenAskedAfterTurningOn()
    {
        var service = new FakeService();
        var host = new FakeHost { Enabled = false };
        await using var scheduler = CreateScheduler(service);

        scheduler.Start(host);
        await WaitUntilAsync(() => scheduler.StatusText == "Turned off.", "never reported being off");
        Assert.Equal(0, service.Runs);

        host.Enabled = true;
        scheduler.RequestRun();
        await WaitUntilAsync(() => service.Runs == 1, "the requested pass never ran");
    }

    [Fact]
    public async Task Scheduler_AnInterruptedPassIsRetriedWhenIdleAgain()
    {
        var service = new FakeService();
        var attempts = 0;
        service.Behavior = _ => Task.FromResult(
            Interlocked.Increment(ref attempts) == 1
                ? new CompressionRunResult(0, 0, 0, 0, true, true)
                : new CompressionRunResult(1, 1, 0, 100, true, false));
        await using var scheduler = CreateScheduler(service);

        scheduler.Start(new FakeHost());

        await WaitUntilAsync(() => service.Runs == 2, "the interrupted pass was not retried");
    }

    [Fact]
    public async Task Scheduler_StopCancelsAPassInFlight()
    {
        var service = new FakeService();
        using var started = new ManualResetEventSlim();
        service.Behavior = async token =>
        {
            started.Set();
            await Task.Delay(Timeout.Infinite, token);
            return CompressionRunResult.EncoderUnavailable;
        };
        await using var scheduler = CreateScheduler(service);
        scheduler.Start(new FakeHost());
        Assert.True(started.Wait(TimeSpan.FromSeconds(10)));

        await scheduler.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, service.Runs);
    }

    [Fact]
    public async Task Scheduler_AFailingPassIsObservedAndReported()
    {
        var service = new FakeService { Behavior = _ => throw new InvalidOperationException("boom") };
        await using var scheduler = CreateScheduler(service);

        scheduler.Start(new FakeHost());

        await WaitUntilAsync(() => scheduler.StatusText.Contains("stopped", StringComparison.Ordinal), "the failure was not reported");
        await scheduler.StopAsync();
    }

    [Fact]
    public async Task Scheduler_ForwardsFileChanges()
    {
        var service = new FakeService();
        await using var scheduler = CreateScheduler(service);
        RecordingFilesChangedEventArgs? seen = null;
        scheduler.RecordingFilesChanged += (_, e) => seen = e;

        service.Raise(new RecordingFilesChangedEventArgs("abc", null, null, "mix.flac"));

        Assert.Equal("mix.flac", seen?.MixFile);
    }

    // ---- the real Media Foundation round trip --------------------------------------------------------

    private static float RoundTripSample(int frame) =>
        frame % 1000 == 0 ? 1.5f : 0.9f * MathF.Sin(frame * 0.013f) * MathF.Cos(frame * 0.0007f);

    [Fact]
    public async Task RealCodec_RoundTripsAGeneratedWav_FramesAndSamplesWithin24BitQuantization()
    {
        var codec = new MediaFoundationFlacCodec(NullLogger<MediaFoundationFlacCodec>.Instance);
        using var library = new Library();
        const int Frames = 64_321; // deliberately not a round block size
        var (paths, _) = await library.AddAsync(ageDays: 30, computer: null);
        var micPath = Path.Combine(paths.DirectoryPath, "mic.wav");
        WriteWav(micPath, Frames, RoundTripSample);
        using var service = CreateService(library, codec);

        var result = await service.RunAsync(14, new FakeGate(), CancellationToken.None);

        if (!codec.IsAvailable)
        {
            // Not skipped silently: this machine has no Media Foundation FLAC encoder, so the service must say so and change nothing.
            Assert.False(result.EncoderAvailable);
            Assert.True(File.Exists(micPath));
            return;
        }

        Assert.Equal(2, result.FilesCompressed);
        Assert.Equal(0, result.FilesFailed);
        var flacPath = Path.Combine(paths.DirectoryPath, "mic.flac");
        Assert.True(File.Exists(flacPath));
        Assert.False(File.Exists(micPath));
        Assert.True(new FileInfo(flacPath).Length < Frames * 8);
        Assert.Equal("mic.flac", (await library.ReloadAsync(paths)).Microphone.File);

        using var decoded = new AudioFileReader(flacPath);
        Assert.Equal(48_000, decoded.WaveFormat.SampleRate);
        Assert.Equal(2, decoded.WaveFormat.Channels);
        var samples = new float[Frames * 2];
        var read = 0;
        int got;
        while (read < samples.Length && (got = decoded.Read(samples.AsSpan(read))) > 0)
        {
            read += got;
        }

        Assert.Equal(Frames * 2, read);
        Assert.Equal(0, decoded.Read(new float[16])); // nothing beyond the original frame count
        for (var frame = 0; frame < Frames; frame++)
        {
            var expected = Math.Clamp(RoundTripSample(frame), -1f, 1f);
            Assert.True(MathF.Abs(samples[frame * 2] - expected) <= 1f / 8_388_608f, $"left sample {frame}");
            Assert.True(MathF.Abs(samples[(frame * 2) + 1] + expected) <= 1f / 8_388_608f, $"right sample {frame}");
        }
    }

    [Fact]
    public async Task RealCodec_VerifyRejectsAFlacThatDoesNotMatchItsWav()
    {
        var codec = new MediaFoundationFlacCodec(NullLogger<MediaFoundationFlacCodec>.Instance);
        if (!codec.IsAvailable)
        {
            Assert.False(codec.IsAvailable);
            return;
        }

        using var temporary = new TemporaryDirectory();
        var shorter = Path.Combine(temporary.Path, "shorter.wav");
        var longer = Path.Combine(temporary.Path, "longer.wav");
        var flac = Path.Combine(temporary.Path, "shorter.part.flac");
        WriteWav(shorter, 4_800);
        WriteWav(longer, 4_801);
        await Task.Run(() => codec.Encode(shorter, flac, CancellationToken.None));

        codec.Verify(shorter, flac, CancellationToken.None);
        Assert.Throws<InvalidDataException>(() => codec.Verify(longer, flac, CancellationToken.None));
    }

    [Fact]
    public async Task EveryReader_FollowsTheMetadataName_ForACompressedRecording()
    {
        var codec = new MediaFoundationFlacCodec(NullLogger<MediaFoundationFlacCodec>.Instance);
        if (!codec.IsAvailable)
        {
            Assert.False(codec.IsAvailable);
            return;
        }

        using var library = new Library();
        var (paths, _) = await library.AddAsync(ageDays: 30, computer: null, frames: 96_000);
        using var service = CreateService(library, codec);
        await service.RunAsync(14, new FakeGate(), CancellationToken.None);
        var item = (await library.Storage.GetHistoryAsync()).Single();

        Assert.Equal(Path.Combine(paths.DirectoryPath, "mix.flac"), item.MixPath);

        // Waveform
        var peaks = WaveformService.ComputePeaks(item.MixPath, 4, CancellationToken.None);
        Assert.Equal(4, peaks.Length);
        Assert.All(peaks, peak => Assert.InRange(peak, 0.4f, 0.51f));

        // Playback reader (what PlaybackService opens): length, seeking and reading all work on .flac.
        using (var playback = new AudioFileReader(item.MixPath))
        {
            Assert.InRange(playback.TotalTime.TotalSeconds, 1.99, 2.01);
            playback.CurrentTime = TimeSpan.FromSeconds(1);
            Assert.InRange(playback.CurrentTime.TotalSeconds, 0.99, 1.01);
            Assert.True(playback.Read(new float[480]) > 0);
        }

        // Transcription and speaker re-identification both go through the preprocessor.
        await using var prepared = await new AudioTranscriptionPreprocessor().PrepareAsync(
            Path.Combine(paths.DirectoryPath, item.Metadata.Microphone.File!), paths.DirectoryPath, "mic");
        using var prepared16k = new WaveFileReader(prepared.FilePath);
        Assert.Equal(16_000, prepared16k.WaveFormat.SampleRate);
        Assert.Equal(1, prepared16k.WaveFormat.Channels);
        Assert.InRange(prepared16k.TotalTime.TotalSeconds, 1.99, 2.01);
    }
}
