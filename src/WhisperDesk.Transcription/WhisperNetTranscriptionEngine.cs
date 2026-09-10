using Microsoft.Extensions.Logging;
using Whisper.net;
using Whisper.net.LibraryLoader;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription;

public sealed class WhisperNetTranscriptionEngine(
    IModelManager modelManager,
    AudioTranscriptionPreprocessor preprocessor,
    RecordingStateMachine recordingStateMachine,
    IAccelerationManager acceleration,
    INativeLogBridge nativeLogBridge,
    ILogger<WhisperNetTranscriptionEngine> logger) : ITranscriptionEngine
{
    public Task<Transcript> TranscribeAsync(
        TranscriptionRequest request,
        IProgress<TranscriptionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (recordingStateMachine.State is RecordingState.Preparing or RecordingState.Recording or RecordingState.Stopping)
        {
            throw new InvalidOperationException("Transcription is available only after recording has completely stopped.");
        }

        if (!modelManager.IsInstalled(request.Model))
        {
            throw new FileNotFoundException(
                $"The selected {request.Model} model is not installed. Download it before transcribing.",
                modelManager.GetModelPath(request.Model));
        }

        return Task.Run(() => TranscribeCoreAsync(request, progress, cancellationToken), cancellationToken);
    }

    private async Task<Transcript> TranscribeCoreAsync(
        TranscriptionRequest request,
        IProgress<TranscriptionProgress>? progress,
        CancellationToken cancellationToken)
    {
        var tracks = CreateTrackList(request);
        if (tracks.Count == 0)
        {
            throw new FileNotFoundException("No source audio track is available for transcription.");
        }

        logger.LogInformation(
            "Transcription started for recording {RecordingId} with model {Model}, language {Language}, and {TrackCount} track(s)",
            request.RecordingId,
            request.Model,
            request.Language,
            tracks.Count);

        var results = new List<TranscriptSegment>();
        var errors = new List<string>();
        WhisperFactory factory;
        using (nativeLogBridge.Attach())
        {
            factory = WhisperFactory.FromPath(
                modelManager.GetModelPath(request.Model),
                new WhisperFactoryOptions
                {
                    UseGpu = acceleration.SelectedBackend != ComputeBackend.Cpu,
                    GpuDevice = request.GpuDeviceIndex,
                    UseFlashAttention = request.UseFlashAttention,
                });
        }

        using (factory)
        {
            var runtimeInfo = WhisperFactory.GetRuntimeInfo();
            logger.LogInformation(
                "Whisper runtime loaded: backend {Backend}; device {Device}; runtime {RuntimeInfo}",
                RuntimeOptions.LoadedLibrary,
                nativeLogBridge.DeviceDescription ?? "not reported",
                runtimeInfo);

            for (var index = 0; index < tracks.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var track = tracks[index];
                try
                {
                    progress?.Report(new TranscriptionProgress(
                        index + 1,
                        tracks.Count,
                        track.Source,
                        TimeSpan.Zero,
                        request.Duration,
                        $"Preparing {GetSourceLabel(track.Source)} audio with {RuntimeOptions.LoadedLibrary ?? RuntimeLibrary.Cpu} · {runtimeInfo}"));

                    await using var prepared = await preprocessor.PrepareAsync(
                        track.Path,
                        request.RecordingDirectory,
                        track.Source.ToString().ToLowerInvariant(),
                        cancellationToken).ConfigureAwait(false);

                    var builder = factory.CreateBuilder()
                        .WithThreads(acceleration.ResolveThreadCount(request.ThreadCount));
                    if (string.Equals(request.Language, "auto", StringComparison.OrdinalIgnoreCase))
                    {
                        builder.WithLanguageDetection();
                    }
                    else
                    {
                        builder.WithLanguage(request.Language);
                    }

                    using var processor = builder.Build();
                    await using var audio = File.OpenRead(prepared.FilePath);
                    await foreach (var segment in processor.ProcessAsync(audio, cancellationToken).ConfigureAwait(false))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var text = segment.Text.Trim();
                        if (text.Length == 0)
                        {
                            continue;
                        }

                        results.Add(new TranscriptSegment
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            Source = track.Source,
                            Start = segment.Start,
                            End = segment.End,
                            OriginalText = text,
                            Text = text,
                        });
                        progress?.Report(new TranscriptionProgress(
                            index + 1,
                            tracks.Count,
                            track.Source,
                            segment.End,
                            prepared.Duration,
                            $"Transcribing {GetSourceLabel(track.Source)} audio"));
                    }

                    logger.LogInformation(
                        "Transcription source {Source} completed for recording {RecordingId}",
                        track.Source,
                        request.RecordingId);
                }
                catch (OperationCanceledException)
                {
                    logger.LogInformation("Transcription canceled for recording {RecordingId}", request.RecordingId);
                    throw;
                }
                catch (Exception exception)
                {
                    var error = $"{GetSourceLabel(track.Source)} transcription failed: {exception.Message}";
                    errors.Add(error);
                    logger.LogError(
                        exception,
                        "Transcription source {Source} failed for recording {RecordingId}",
                        track.Source,
                        request.RecordingId);
                }
            }
        }

        var transcript = new Transcript
        {
            RecordingId = request.RecordingId,
            GeneratedAt = DateTimeOffset.Now,
            Model = request.Model,
            Language = request.Language,
            DurationMs = (long)Math.Round(request.Duration.TotalMilliseconds),
            Status = errors.Count == 0 ? TranscriptStatus.Complete : TranscriptStatus.Partial,
            Segments = TranscriptMerger.Merge(
                results.Where(segment => segment.Source is TranscriptSource.You or TranscriptSource.Imported),
                results.Where(segment => segment.Source == TranscriptSource.Computer)).ToList(),
            Errors = errors,
        };

        logger.LogInformation(
            "Transcription finished for recording {RecordingId}: {Status}, {SegmentCount} segments, {ErrorCount} errors",
            request.RecordingId,
            transcript.Status,
            transcript.Segments.Count,
            transcript.Errors.Count);
        return transcript;
    }

    private static List<SourceTrack> CreateTrackList(TranscriptionRequest request)
    {
        var tracks = new List<SourceTrack>();
        if (!string.IsNullOrWhiteSpace(request.MicrophonePath))
        {
            tracks.Add(new SourceTrack(
                request.MicrophonePath,
                string.IsNullOrWhiteSpace(request.ComputerPath) ? request.SingleTrackSource : TranscriptSource.You));
        }

        if (!string.IsNullOrWhiteSpace(request.ComputerPath))
        {
            tracks.Add(new SourceTrack(request.ComputerPath, TranscriptSource.Computer));
        }

        return tracks;
    }

    private static string GetSourceLabel(TranscriptSource source) => source switch
    {
        TranscriptSource.You => "microphone",
        TranscriptSource.Computer => "computer",
        _ => "imported",
    };

    private sealed record SourceTrack(string Path, TranscriptSource Source);
}
