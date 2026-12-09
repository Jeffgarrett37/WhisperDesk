using System.Net;
using System.Net.Http;
using WhisperDesk.App.Services;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Audio.Devices;
using WhisperDesk.Audio.Models;
using WhisperDesk.Audio.Playback;
using WhisperDesk.Audio.Recovery;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Settings;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Speakers;
using WhisperDesk.Transcription.Speech;
using WhisperDesk.Update;

namespace WhisperDesk.Tests;

/// <summary>
/// In-memory test doubles for MainWindowViewModel/TranscriptionViewModel tests.
/// None of these touch audio hardware, download a model, or run real inference.
/// </summary>
internal sealed class FakeClipboardService : IClipboardService
{
    public string? LastText { get; private set; }

    public void SetText(string text) => LastText = text;
}

internal sealed class ThrowingClipboardService : IClipboardService
{
    public void SetText(string text) =>
        throw new InvalidOperationException("The Windows clipboard is in use by another application.");
}

internal sealed class FakeDesktopDialogService : IDesktopDialogService
{
    public string? AudioImportPath { get; set; }

    public string? TranscriptExportPath { get; set; }

    public bool ConfirmDeleteResult { get; set; } = true;

    public string? LastConfirmDeleteRecordingName { get; private set; }

    public List<string> OpenedFolders { get; } = [];

    public List<string> RevealedFiles { get; } = [];

    public string? ChooseAudioImport() => AudioImportPath;

    public string? ChooseTranscriptExport(string suggestedBaseName, TranscriptExportFormat format) => TranscriptExportPath;

    public bool ConfirmRecordingDelete(string recordingName)
    {
        LastConfirmDeleteRecordingName = recordingName;
        return ConfirmDeleteResult;
    }

    public string? LastConfirmDeleteTag { get; private set; }

    public bool ConfirmTagDelete(string tag, int recordingCount)
    {
        LastConfirmDeleteTag = tag;
        return ConfirmDeleteResult;
    }

    public string? LastConfirmDeleteVoice { get; private set; }

    public bool ConfirmVoiceDelete(string name)
    {
        LastConfirmDeleteVoice = name;
        return ConfirmDeleteResult;
    }

    public void OpenFolder(string path) => OpenedFolders.Add(path);

    public void RevealFile(string path) => RevealedFiles.Add(path);
}

internal sealed class NoOpAudioDeviceService : IAudioDeviceService
{
    public IReadOnlyList<AudioDeviceInfo> Microphones { get; set; } = [];

    public IReadOnlyList<AudioDeviceInfo> Outputs { get; set; } = [];

    public string? DefaultMicrophoneId { get; set; }

    public Task<IReadOnlyList<AudioDeviceInfo>> GetMicrophonesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Microphones);

    public Task<IReadOnlyList<AudioDeviceInfo>> GetOutputDevicesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Outputs);

    public Task<string?> GetDefaultMicrophoneIdAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(DefaultMicrophoneId);
}

internal sealed class NoOpProcessApplicationService : IProcessApplicationService
{
    public Task<IReadOnlyList<ProcessApplicationInfo>> GetApplicationsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ProcessApplicationInfo>>([]);
}

internal sealed class NoOpRecordingService : IRecordingService
{
    public RecordingProgress Progress { get; } = new(
        RecordingState.Idle,
        TimeSpan.Zero,
        0f,
        0f,
        false,
        false,
        "Ready to record",
        null);

    public RecordingCatalogItem? LastRecording => null;

    public Task StartAsync(RecordingRequest request, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("Recording is not available in this test environment.");

    public Task<RecordingCatalogItem?> StopAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<RecordingCatalogItem?>(null);

    public Task<SourceSwitchResult> SwitchSourceDeviceAsync(
        RecordingSourceKind source,
        AudioDeviceInfo device,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new SourceSwitchResult(false, "Not available in this test environment."));

    public RecordingMarker? AddMarker() => null;

    public void Reset()
    {
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FakeRecordingRecoveryService : IRecordingRecoveryService
{
    public RecordingRecoveryOutcome Outcome { get; set; }

    public Exception? ThrowOnRecover { get; set; }

    public int CallCount { get; private set; }

    public Task<RecordingRecoveryOutcome> RecoverInterruptedRecordingsAsync(CancellationToken cancellationToken = default)
    {
        CallCount++;
        if (ThrowOnRecover is not null)
        {
            return Task.FromException<RecordingRecoveryOutcome>(ThrowOnRecover);
        }

        return Task.FromResult(Outcome);
    }
}

internal sealed class StubRecordingService : IRecordingService
{
    private RecordingState state = RecordingState.Idle;

    public RecordingCatalogItem? StopResult { get; set; }

    /// <summary>Replaces the idle progress (levels, elapsed time, destination); its State is always the stub's own.</summary>
    public RecordingProgress? ProgressOverride { get; set; }

    /// <summary>Runs when the view model asks to start, before the state moves to Recording (ordering tests).</summary>
    public Action? OnStart { get; set; }

    /// <summary>When set, <see cref="StartAsync"/> throws it, as a device that cannot be opened does.</summary>
    public Exception? StartFailure { get; set; }

    public RecordingProgress Progress => ProgressOverride is { } over
        ? over with { State = state, MarkerCount = Markers.Count }
        : new(state, TimeSpan.Zero, 0f, 0f, false, false, "Ready to record", null, MarkerCount: Markers.Count);

    /// <summary>How many times the view model asked for the finished recording (only an automatic stop does).</summary>
    public int LastRecordingReads { get; private set; }

    public RecordingCatalogItem? LastRecording
    {
        get
        {
            LastRecordingReads++;
            return StopResult;
        }
    }

    /// <summary>Lets a test move the service on by itself, as an automatic stop does.</summary>
    public void SetState(RecordingState value) => state = value;

    public Task StartAsync(RecordingRequest request, CancellationToken cancellationToken = default)
    {
        OnStart?.Invoke();
        if (StartFailure is not null)
        {
            state = RecordingState.Error;
            throw StartFailure;
        }

        state = RecordingState.Recording;
        return Task.CompletedTask;
    }

    public Task<RecordingCatalogItem?> StopAsync(CancellationToken cancellationToken = default)
    {
        state = RecordingState.Completed;
        return Task.FromResult(StopResult);
    }

    public Task<SourceSwitchResult> SwitchSourceDeviceAsync(
        RecordingSourceKind source,
        AudioDeviceInfo device,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new SourceSwitchResult(false, "Not available in this test environment."));

    /// <summary>Markers the view model asked for, in order (only accepted while the stub is Recording).</summary>
    public List<RecordingMarker> Markers { get; } = [];

    public RecordingMarker? AddMarker()
    {
        if (state != RecordingState.Recording)
        {
            return null;
        }

        var marker = new RecordingMarker((long)(Progress.Elapsed.TotalMilliseconds));
        Markers.Add(marker);
        return marker;
    }

    public void Reset() => state = RecordingState.Idle;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FakePlaybackService : IPlaybackService
{
    public event EventHandler? PlaybackChanged;

    public string? OpenedPath { get; private set; }

    public bool IsClosed { get; private set; } = true;

    public bool IsPlaying { get; private set; }

    public bool IsPaused { get; private set; }

    public TimeSpan Position { get; private set; }

    public TimeSpan Duration { get; private set; } = TimeSpan.FromSeconds(1);

    public TimeSpan? LastSeek { get; private set; }

    public double PlaybackRate { get; set; } = 1.0;

    /// <summary>Sets where playback is and how long the open file is, as a longer real recording would report.</summary>
    public void Configure(TimeSpan position, TimeSpan duration)
    {
        Position = position;
        Duration = duration;
    }

    public Task OpenAsync(string filePath, CancellationToken cancellationToken = default)
    {
        OpenedPath = filePath;
        IsClosed = false;
        Position = TimeSpan.Zero;
        Duration = TimeSpan.FromSeconds(5);
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task CloseAsync()
    {
        IsClosed = true;
        IsPlaying = false;
        OpenedPath = null;
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public void Play()
    {
        IsPlaying = true;
        IsPaused = false;
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Pause()
    {
        IsPlaying = false;
        IsPaused = true;
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        IsPlaying = false;
        IsPaused = false;
        Position = TimeSpan.Zero;
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Seek(TimeSpan position)
    {
        LastSeek = position;
        Position = position;
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public ValueTask DisposeAsync() => new(CloseAsync());
}

internal sealed class InMemorySettingsStore : ISettingsStore
{
    private ApplicationSettings settings = new();

    public ApplicationSettings Current => settings;

    public Task<ApplicationSettings> LoadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(settings);

    public Task SaveAsync(ApplicationSettings value, CancellationToken cancellationToken = default)
    {
        settings = value;
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryUpdateCredentialStore : IUpdateCredentialStore
{
    public string? Token { get; private set; }

    public Task<string?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Token);

    public Task SaveAsync(string token, CancellationToken cancellationToken = default)
    {
        Token = token;
        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        Token = null;
        return Task.CompletedTask;
    }
}

internal sealed class StubUpdateService : IUpdateService
{
    public UpdateCheckResult CheckResult { get; set; } = new(null, "Up to date.");

    public int CheckCalls { get; private set; }

    public string? LastToken { get; private set; }

    public bool? LastIncludePrereleases { get; private set; }

    public Task<UpdateCheckResult> CheckAsync(string? token, bool includePrereleases, CancellationToken cancellationToken = default)
    {
        CheckCalls++;
        LastToken = token;
        LastIncludePrereleases = includePrereleases;
        return Task.FromResult(CheckResult);
    }

    public Task<UpdateInstaller> DownloadAsync(
        UpdateRelease release,
        string? token,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("Update download is not available in this test double.");

    public void LaunchInstaller(UpdateInstaller installer) =>
        throw new InvalidOperationException("Installer launch is not available in this test double.");
}

internal sealed class StubModelManager : IModelManager
{
    private readonly HashSet<TranscriptionModel> installed = [TranscriptionModel.SmallEn];

    /// <summary>Replaces the set of installed models (the stub knows only Tiny and Small).</summary>
    public void SetInstalled(params TranscriptionModel[] models)
    {
        installed.Clear();
        installed.UnionWith(models);
    }

    public IReadOnlyList<ModelDescriptor> GetModels() =>
    [
        new(TranscriptionModel.TinyEn, "Tiny (English)", "Fastest, least accurate", "ggml-tiny.en.bin", installed.Contains(TranscriptionModel.TinyEn), 75_000_000, 75_000_000),
        new(TranscriptionModel.SmallEn, "Small (English)", "Balanced default", "ggml-small.en.bin", installed.Contains(TranscriptionModel.SmallEn), 465_000_000, 465_000_000),
    ];

    public string GetModelPath(TranscriptionModel model) => $"stub-model-{model}.bin";

    public bool IsInstalled(TranscriptionModel model) => installed.Contains(model);

    public TranscriptionModel GetRecommendedModel(ComputeBackend backend) =>
        backend is ComputeBackend.Cuda or ComputeBackend.Vulkan
            ? TranscriptionModel.LargeV3Turbo
            : TranscriptionModel.SmallEn;

    public Task DownloadAsync(
        TranscriptionModel model,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        installed.Add(model);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(TranscriptionModel model, CancellationToken cancellationToken = default)
    {
        installed.Remove(model);
        return Task.CompletedTask;
    }
}

internal sealed class StubSpeakerModelManager : ISpeakerModelManager
{
    public bool IsInstalled { get; set; } = true;

    public long ApproximateSizeBytes => 45_586_674;

    public string SegmentationModelPath => "stub-pyannote-segmentation-3.0.onnx";

    public string EmbeddingModelPath => "stub-3dspeaker-eres2net-base-16k.onnx";

    public int DownloadCalls { get; private set; }

    public int DeleteCalls { get; private set; }

    public Task DownloadAsync(IProgress<ModelDownloadProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        DownloadCalls++;
        progress?.Report(new ModelDownloadProgress(ApproximateSizeBytes, ApproximateSizeBytes));
        IsInstalled = true;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        DeleteCalls++;
        IsInstalled = false;
        return Task.CompletedTask;
    }
}

internal sealed class StubSpeechModelManager : ISpeechModelManager
{
    public bool IsInstalled { get; set; }

    public long ApproximateSizeBytes => 885_098;

    public string ModelPath => "stub-ggml-silero-v5.1.2.bin";

    public int DownloadCalls { get; private set; }

    public int DeleteCalls { get; private set; }

    public Task DownloadAsync(IProgress<ModelDownloadProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        DownloadCalls++;
        progress?.Report(new ModelDownloadProgress(ApproximateSizeBytes, ApproximateSizeBytes));
        IsInstalled = true;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        DeleteCalls++;
        IsInstalled = false;
        return Task.CompletedTask;
    }
}

/// <summary>
/// A speech model manager test double whose <see cref="DownloadAsync"/> blocks until the test calls
/// <see cref="Release"/>, mirroring <see cref="GatedDownloadModelManager"/>. Lets a test observe
/// <c>IsBusy</c>-gated UI state (e.g. <c>CanDownloadSpeechModel</c>/<c>CanRemoveSpeechModel</c>)
/// while a download is in flight.
/// </summary>
internal sealed class GatedDownloadSpeechModelManager : ISpeechModelManager
{
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Started => started.Task;

    public void Release() => release.TrySetResult();

    public bool IsInstalled { get; private set; }

    public long ApproximateSizeBytes => 885_098;

    public string ModelPath => "gated-ggml-silero-v5.1.2.bin";

    public async Task DownloadAsync(IProgress<ModelDownloadProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        started.TrySetResult();
        await release.Task;
        IsInstalled = true;
    }

    public Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        IsInstalled = false;
        return Task.CompletedTask;
    }
}

/// <summary>
/// A speech detector test double whose result is scripted per call via <see cref="Enqueue"/>. Never
/// touches Whisper.net's native VAD or a real model.
/// </summary>
internal sealed class StubSpeechDetector : ISpeechDetector
{
    private readonly Queue<IReadOnlyList<SpeechSpan>> results = new();

    public int CallCount { get; private set; }

    public List<string> RequestedPaths { get; } = [];

    public Exception? ThrowOnNextCall { get; set; }

    public void Enqueue(IReadOnlyList<SpeechSpan> spans) => results.Enqueue(spans);

    public Task<IReadOnlyList<SpeechSpan>> DetectAsync(
        string preprocessedWavPath,
        int threadCount,
        CancellationToken cancellationToken = default)
    {
        CallCount++;
        RequestedPaths.Add(preprocessedWavPath);
        if (ThrowOnNextCall is { } exception)
        {
            ThrowOnNextCall = null;
            throw exception;
        }

        return Task.FromResult(results.Count > 0 ? results.Dequeue() : (IReadOnlyList<SpeechSpan>)[]);
    }
}

/// <summary>
/// A speaker re-identifier test double: records requests, optionally reassigns the requested source's
/// segments to scripted ids, and can be held open to exercise Cancel.
/// </summary>
internal sealed class StubSpeakerReidentifier : ISpeakerReidentifier
{
    public List<SpeakerReidentificationRequest> Requests { get; } = [];

    public Func<SpeakerReidentificationRequest, Transcript>? Result { get; set; }

    public TaskCompletionSource? Gate { get; set; }

    public Task<Transcript> ReidentifyAsync(
        SpeakerReidentificationRequest request,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        return RunAsync(request, progress, cancellationToken);
    }

    private async Task<Transcript> RunAsync(SpeakerReidentificationRequest request, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(0.5);
        if (Gate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Result?.Invoke(request) ?? request.Transcript;
    }
}

/// <summary>
/// A speaker diarizer test double whose result is scripted per call via <see cref="Enqueue"/>.
/// Never touches sherpa-onnx natives or real models.
/// </summary>
internal sealed class StubSpeakerDiarizer : ISpeakerDiarizer
{
    private readonly Queue<IReadOnlyList<SpeakerSpan>> results = new();

    public int CallCount { get; private set; }

    public Exception? ThrowOnNextCall { get; set; }

    /// <summary>
    /// When set, <see cref="DiarizeAsync"/> ignores <c>cancellationToken</c> for this long before
    /// returning (or throwing, if by then the token was cancelled) — modelling a native chunk that
    /// cannot be interrupted mid-flight, the exact realistic window
    /// <see cref="WhisperDesk.Transcription.Speakers.CancellableSpeakerDiarization"/> is built for.
    /// </summary>
    public TimeSpan? SimulateUncancellableDelay { get; set; }

    public void Enqueue(IReadOnlyList<SpeakerSpan> spans) => results.Enqueue(spans);

    /// <summary>The per-cluster voice centroids every <see cref="DiarizeWithCentroidsAsync"/> call returns.</summary>
    public Dictionary<int, SpeakerVoiceCentroid> Centroids { get; } = [];

    public async Task<SpeakerDiarizationResult> DiarizeWithCentroidsAsync(
        string wav16kMonoPath,
        int expectedSpeakerCount,
        int threadCount,
        double matchThreshold,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var spans = await DiarizeAsync(wav16kMonoPath, expectedSpeakerCount, threadCount, matchThreshold, progress, cancellationToken);
        return new SpeakerDiarizationResult(spans, new Dictionary<int, SpeakerVoiceCentroid>(Centroids));
    }

    public async Task<IReadOnlyList<SpeakerSpan>> DiarizeAsync(
        string wav16kMonoPath,
        int expectedSpeakerCount,
        int threadCount,
        double matchThreshold,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        CallCount++;
        if (SimulateUncancellableDelay is { } delay)
        {
            await Task.Delay(delay, CancellationToken.None).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (ThrowOnNextCall is { } exception)
        {
            ThrowOnNextCall = null;
            throw exception;
        }

        progress?.Report(1d);
        return results.Count > 0 ? results.Dequeue() : (IReadOnlyList<SpeakerSpan>)[];
    }
}

/// <summary>
/// A test <see cref="HttpMessageHandler"/> that answers each request from a queued list of
/// factory functions, so a test can script an exact sequence of responses (and inspect the
/// requests that were made).
/// </summary>
internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> responders = new();

    public List<HttpRequestMessage> Requests { get; } = [];

    public void Enqueue(Func<HttpRequestMessage, HttpResponseMessage> responder) => responders.Enqueue(responder);

    public void Enqueue(HttpStatusCode status, string body, string? mediaType = "application/json") =>
        Enqueue(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, mediaType ?? "application/json"),
        });

    public void EnqueueBytes(byte[] payload) =>
        Enqueue(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload),
        });

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        if (responders.Count == 0)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        return Task.FromResult(responders.Dequeue()(request));
    }
}

internal sealed class StubAccelerationPackManager : IAccelerationPackManager
{
    public string PackVersion => "1.9.1";

    public bool IsInstalled { get; set; }

    public int DownloadCalls { get; private set; }

    public int DeleteCalls { get; private set; }

    public Task DownloadAsync(
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        DownloadCalls++;
        progress?.Report(new ModelDownloadProgress(1, 1));
        IsInstalled = true;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        DeleteCalls++;
        IsInstalled = false;
        return Task.CompletedTask;
    }
}

internal sealed class GatedDownloadModelManager : IModelManager
{
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly HashSet<TranscriptionModel> installed = [TranscriptionModel.SmallEn];

    public Task Started => started.Task;

    public void Release() => release.TrySetResult();

    public IReadOnlyList<ModelDescriptor> GetModels() =>
    [
        new(TranscriptionModel.TinyEn, "Tiny.en", "Fastest", "ggml-tiny.en.bin", installed.Contains(TranscriptionModel.TinyEn), null, 77_700_000),
        new(TranscriptionModel.SmallEn, "Small.en", "Balanced", "ggml-small.en.bin", installed.Contains(TranscriptionModel.SmallEn), 487_600_000, 487_600_000),
    ];

    public string GetModelPath(TranscriptionModel model) => $"gated-{model}.bin";

    public bool IsInstalled(TranscriptionModel model) => installed.Contains(model);

    public TranscriptionModel GetRecommendedModel(ComputeBackend backend) => TranscriptionModel.SmallEn;

    public async Task DownloadAsync(
        TranscriptionModel model,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        started.TrySetResult();
        await release.Task;
        installed.Add(model);
    }

    public Task DeleteAsync(TranscriptionModel model, CancellationToken cancellationToken = default)
    {
        installed.Remove(model);
        return Task.CompletedTask;
    }
}

/// <summary>
/// A model manager with three models (Small.en installed, Large v3 Turbo recommended but missing, Medium Q5_0
/// missing) whose download reports 38 % and then waits for <see cref="Release"/> or cancellation, so Settings →
/// Models can be observed (and rendered) with a download in flight.
/// </summary>
internal sealed class ProgressingModelManager : IModelManager
{
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly HashSet<TranscriptionModel> installed = [TranscriptionModel.SmallEn];

    public Task Started => started.Task;

    public void Release() => release.TrySetResult();

    public IReadOnlyList<ModelDescriptor> GetModels() =>
    [
        new(TranscriptionModel.SmallEn, "Small.en", "English only · good balance for interviews", "ggml-small.en.bin", installed.Contains(TranscriptionModel.SmallEn), 488_000_000, 488_000_000),
        new(TranscriptionModel.LargeV3Turbo, "Large v3 Turbo", "Multilingual · best accuracy", "ggml-large-v3-turbo.bin", installed.Contains(TranscriptionModel.LargeV3Turbo), null, 1_700_000_000),
        new(TranscriptionModel.MediumEnQ5_0, "Medium Q5_0", "Quantised · downloading", "ggml-medium.en-q5_0.bin", installed.Contains(TranscriptionModel.MediumEnQ5_0), null, 565_000_000),
    ];

    public string GetModelPath(TranscriptionModel model) => $"progressing-{model}.bin";

    public bool IsInstalled(TranscriptionModel model) => installed.Contains(model);

    public TranscriptionModel GetRecommendedModel(ComputeBackend backend) => TranscriptionModel.LargeV3Turbo;

    public async Task DownloadAsync(
        TranscriptionModel model,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress?.Report(new ModelDownloadProgress(38, 100));
        started.TrySetResult();
        await release.Task.WaitAsync(cancellationToken);
        installed.Add(model);
    }

    public Task DeleteAsync(TranscriptionModel model, CancellationToken cancellationToken = default)
    {
        installed.Remove(model);
        return Task.CompletedTask;
    }
}

/// <summary>
/// A transcription engine whose completion is controlled by the test via <see cref="Release"/>,
/// used to deterministically reproduce races between an in-flight transcription and a recording switch.
/// Deliberately does not honor <paramref name="cancellationToken"/> in <see cref="TranscribeAsync"/>: it
/// models a native inference call already committed past the point where cooperative cancellation would
/// take effect, which is the exact realistic window the reproduced race depends on.
/// </summary>
internal sealed class GatedTranscriptionEngine : ITranscriptionEngine
{
    private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Release() => gate.TrySetResult();

    public async Task<Transcript> TranscribeAsync(
        TranscriptionRequest request,
        IProgress<TranscriptionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        await gate.Task;
        return new Transcript
        {
            RecordingId = request.RecordingId,
            GeneratedAt = DateTimeOffset.Now,
            Model = request.Model,
            Language = request.Language,
            DurationMs = (long)request.Duration.TotalMilliseconds,
            Status = TranscriptStatus.Complete,
            Segments =
            [
                new TranscriptSegment
                {
                    Id = "gated-seg-1",
                    Source = request.SingleTrackSource,
                    Start = TimeSpan.Zero,
                    End = TimeSpan.FromSeconds(1),
                    OriginalText = "Gated text",
                    Text = "Gated text",
                },
            ],
        };
    }
}

/// <summary>
/// Wraps a real <see cref="ITranscriptRepository"/> for TryLoadAsync, but records SaveAsync's arguments
/// and completes without honoring the cancellation token, so a test can observe exactly which directory
/// a save targeted even when the caller's token is already cancelled by the time SaveAsync is reached.
/// </summary>
internal sealed class SaveDestinationSpyTranscriptRepository(ITranscriptRepository inner) : ITranscriptRepository
{
    public string? LastSavedDirectory { get; private set; }

    public Task SaveAsync(string recordingDirectory, Transcript transcript, CancellationToken cancellationToken = default)
    {
        LastSavedDirectory = recordingDirectory;
        return Task.CompletedTask;
    }

    public Task<Transcript?> TryLoadAsync(string recordingDirectory, CancellationToken cancellationToken = default) =>
        inner.TryLoadAsync(recordingDirectory, cancellationToken);

    public Task<TranscriptStatus?> TryGetStatusAsync(string recordingDirectory, CancellationToken cancellationToken = default) =>
        inner.TryGetStatusAsync(recordingDirectory, cancellationToken);
}

internal sealed class StubTranscriptionEngine : ITranscriptionEngine
{
    public Task<Transcript> TranscribeAsync(
        TranscriptionRequest request,
        IProgress<TranscriptionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var transcript = new Transcript
        {
            RecordingId = request.RecordingId,
            GeneratedAt = DateTimeOffset.Now,
            Model = request.Model,
            Language = request.Language,
            DurationMs = (long)request.Duration.TotalMilliseconds,
            Status = TranscriptStatus.Complete,
            Segments =
            [
                new TranscriptSegment
                {
                    Id = "seg-1",
                    Source = request.SingleTrackSource,
                    Start = TimeSpan.Zero,
                    End = TimeSpan.FromSeconds(2),
                    OriginalText = "Hello there",
                    Text = "Hello there",
                },
                new TranscriptSegment
                {
                    Id = "seg-2",
                    Source = request.SingleTrackSource,
                    Start = TimeSpan.FromSeconds(2),
                    End = TimeSpan.FromSeconds(4),
                    OriginalText = "General Kenobi",
                    Text = "General Kenobi",
                },
            ],
        };
        // Matches the real engine's post-merge step so tests exercising speaker names/turns don't
        // need a bespoke fake for every scenario.
        TranscriptSpeakers.EnsureConsistent(transcript);
        return Task.FromResult(transcript);
    }
}

/// <summary>
/// A transcription engine that returns a caller-supplied <see cref="Transcript"/> verbatim (captured
/// per call in <see cref="Request"/>), for tests that need a specific segment/speaker shape (e.g. a
/// diarized track that came back with fewer distinct speakers than requested) that the fixed
/// <see cref="StubTranscriptionEngine"/>/<see cref="CapturingTranscriptionEngine"/> doubles cannot
/// produce. <see cref="Result"/> is settable so one instance can be reused across multiple
/// <see cref="TranscribeAsync"/> calls on the same <see cref="WhisperDesk.App.ViewModels.TranscriptionViewModel"/>
/// with a different scripted result each time.
/// </summary>
internal sealed class ScriptedTranscriptionEngine(Transcript result) : ITranscriptionEngine
{
    public Transcript Result { get; set; } = result;

    public TranscriptionRequest? Request { get; private set; }

    public Task<Transcript> TranscribeAsync(
        TranscriptionRequest request,
        IProgress<TranscriptionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Request = request;
        return Task.FromResult(Result);
    }
}

/// <summary>
/// Reproduces just the piece of <see cref="WhisperDesk.Transcription.WhisperNetTranscriptionEngine"/>'s
/// diarization phase that the checkpoint 8b cancellation contract is about: report the diarization-phase
/// progress message, then run a diarize call through the real
/// <see cref="CancellableSpeakerDiarization"/> wrapper. The real engine cannot be unit-tested end to end
/// (it needs an actual Whisper model), so this exercises the exact same production cancellation helper
/// and progress wording a caller like <see cref="TranscriptionViewModel"/> depends on.
/// </summary>
internal sealed class DiarizationPhaseTranscriptionEngine(ISpeakerDiarizer speakerDiarizer) : ITranscriptionEngine
{
    public Exception? LastAbandonedException { get; private set; }

    public bool WasAbandonedCallbackInvoked { get; private set; }

    public async Task<Transcript> TranscribeAsync(
        TranscriptionRequest request,
        IProgress<TranscriptionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress?.Report(new TranscriptionProgress(1, 1, request.SingleTrackSource, TimeSpan.Zero, request.Duration, "Identifying speakers in test audio"));

        await CancellableSpeakerDiarization.RunAsync(
            token => speakerDiarizer.DiarizeAsync("test.wav", request.ExpectedSpeakerCount, request.ThreadCount, request.SpeakerMatchThreshold, null, token),
            exception =>
            {
                WasAbandonedCallbackInvoked = true;
                LastAbandonedException = exception;
            },
            cancellationToken).ConfigureAwait(false);

        return new Transcript
        {
            RecordingId = request.RecordingId,
            GeneratedAt = DateTimeOffset.Now,
            Model = request.Model,
            Language = request.Language,
            DurationMs = (long)request.Duration.TotalMilliseconds,
            Status = TranscriptStatus.Complete,
        };
    }
}

internal sealed class FakeGlobalHotkeyService : WhisperDesk.App.Services.IGlobalHotkeyService
{
    private readonly Dictionary<WhisperDesk.App.Services.HotkeyAction, WhisperDesk.App.Services.HotkeyGesture?> configured = [];

    /// <summary>Gestures that behave as if another application owns them.</summary>
    public HashSet<string> UnavailableGestures { get; } = [];

    public event EventHandler<WhisperDesk.App.Services.HotkeyPressedEventArgs>? HotkeyPressed;

    public event EventHandler? StatusChanged;

    public WhisperDesk.App.Services.HotkeyGesture? GestureFor(WhisperDesk.App.Services.HotkeyAction action) =>
        configured.TryGetValue(action, out var gesture) ? gesture : null;

    public WhisperDesk.App.Services.HotkeyStatus GetStatus(WhisperDesk.App.Services.HotkeyAction action) =>
        GestureFor(action) is not { } gesture
            ? WhisperDesk.App.Services.HotkeyStatus.Off
            : UnavailableGestures.Contains(gesture.Format())
                ? WhisperDesk.App.Services.HotkeyStatus.Unavailable
                : WhisperDesk.App.Services.HotkeyStatus.Active;

    public WhisperDesk.App.Services.HotkeyStatus Configure(
        WhisperDesk.App.Services.HotkeyAction action,
        WhisperDesk.App.Services.HotkeyGesture? gesture)
    {
        configured[action] = gesture;
        StatusChanged?.Invoke(this, EventArgs.Empty);
        return GetStatus(action);
    }

    public void Attach(IntPtr windowHandle)
    {
    }

    public void Press(WhisperDesk.App.Services.HotkeyAction action) =>
        HotkeyPressed?.Invoke(this, new WhisperDesk.App.Services.HotkeyPressedEventArgs(action));

    public void Dispose()
    {
    }
}
