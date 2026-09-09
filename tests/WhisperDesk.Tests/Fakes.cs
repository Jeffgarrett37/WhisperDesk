using WhisperDesk.App.Services;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Audio.Devices;
using WhisperDesk.Audio.Models;
using WhisperDesk.Audio.Playback;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Settings;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Models;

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

internal sealed class FakeDesktopDialogService : IDesktopDialogService
{
    public string? AudioImportPath { get; set; }

    public string? TranscriptExportPath { get; set; }

    public bool ConfirmDeleteResult { get; set; } = true;

    public string? LastConfirmDeleteRecordingName { get; private set; }

    public string? ChooseAudioImport() => AudioImportPath;

    public string? ChooseTranscriptExport(string suggestedBaseName, TranscriptExportFormat format) => TranscriptExportPath;

    public bool ConfirmRecordingDelete(string recordingName)
    {
        LastConfirmDeleteRecordingName = recordingName;
        return ConfirmDeleteResult;
    }
}

internal sealed class NoOpAudioDeviceService : IAudioDeviceService
{
    public Task<IReadOnlyList<AudioDeviceInfo>> GetMicrophonesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AudioDeviceInfo>>([]);

    public Task<IReadOnlyList<AudioDeviceInfo>> GetOutputDevicesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AudioDeviceInfo>>([]);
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

    public void Reset()
    {
    }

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

    public Task<ApplicationSettings> LoadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(settings);

    public Task SaveAsync(ApplicationSettings value, CancellationToken cancellationToken = default)
    {
        settings = value;
        return Task.CompletedTask;
    }
}

internal sealed class StubModelManager : IModelManager
{
    private readonly HashSet<TranscriptionModel> installed = [TranscriptionModel.SmallEn];

    public IReadOnlyList<ModelDescriptor> GetModels() =>
    [
        new(TranscriptionModel.TinyEn, "Tiny (English)", "Fastest, least accurate", "ggml-tiny.en.bin", installed.Contains(TranscriptionModel.TinyEn), 75_000_000),
        new(TranscriptionModel.SmallEn, "Small (English)", "Balanced default", "ggml-small.en.bin", installed.Contains(TranscriptionModel.SmallEn), 465_000_000),
    ];

    public string GetModelPath(TranscriptionModel model) => $"stub-model-{model}.bin";

    public bool IsInstalled(TranscriptionModel model) => installed.Contains(model);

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
        return Task.FromResult(transcript);
    }
}
