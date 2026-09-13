using Microsoft.Extensions.Logging;
using Whisper.net;
using Whisper.net.LibraryLoader;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Speakers;

namespace WhisperDesk.Transcription;

public sealed class WhisperNetTranscriptionEngine(
    IModelManager modelManager,
    AudioTranscriptionPreprocessor preprocessor,
    RecordingStateMachine recordingStateMachine,
    IAccelerationManager acceleration,
    INativeLogBridge nativeLogBridge,
    ISpeakerDiarizer speakerDiarizer,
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

                    var resolvedThreadCount = acceleration.ResolveThreadCount(request.ThreadCount);
                    var builder = factory.CreateBuilder()
                        .WithThreads(resolvedThreadCount);
                    if (string.Equals(request.Language, "auto", StringComparison.OrdinalIgnoreCase))
                    {
                        builder.WithLanguageDetection();
                    }
                    else
                    {
                        builder.WithLanguage(request.Language);
                    }

                    var trackSegments = new List<TranscriptSegment>();
                    // A cancel makes ProcessAsync below throw while the native whisper_full call is
                    // still running on its worker thread. Synchronous Dispose() would throw "Cannot
                    // dispose while processing" (replacing the OperationCanceledException and yielding a
                    // bogus Partial transcript), and the factory would then free a context still in use
                    // and crash the process. DisposeAsync waits for the native call to observe the abort
                    // first, so use it here.
                    await using var processor = builder.Build();
                    await using var audio = File.OpenRead(prepared.FilePath);
                    await foreach (var segment in processor.ProcessAsync(audio, cancellationToken).ConfigureAwait(false))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var text = segment.Text.Trim();
                        if (text.Length == 0)
                        {
                            continue;
                        }

                        trackSegments.Add(new TranscriptSegment
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            Source = track.Source,
                            Start = segment.Start,
                            End = segment.End,
                            OriginalText = text,
                            Text = text,
                            SpeakerId = track.Source == TranscriptSource.You ? "you" : null,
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

                    // Speaker identification runs after Whisper for this track and before `prepared`
                    // (the shared 16 kHz mono preprocessed file) is disposed at the end of this scope.
                    // Only the computer track and imported audio are diarized; the microphone track is
                    // always the single known speaker "you" (assigned above). A diarization failure is
                    // not a track failure: the Whisper text above is kept regardless.
                    if (request.IdentifySpeakers && track.Source != TranscriptSource.You)
                    {
                        try
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            progress?.Report(new TranscriptionProgress(
                                index + 1,
                                tracks.Count,
                                track.Source,
                                prepared.Duration,
                                prepared.Duration,
                                $"Identifying speakers in {GetSourceLabel(track.Source)} audio"));

                            var diarizationProgress = new Progress<double>(fraction => progress?.Report(new TranscriptionProgress(
                                index + 1,
                                tracks.Count,
                                track.Source,
                                TimeSpan.FromMilliseconds(fraction * prepared.Duration.TotalMilliseconds),
                                prepared.Duration,
                                $"Identifying speakers in {GetSourceLabel(track.Source)} audio")));

                            // A cancel must return control promptly even though sherpa-onnx cannot abort a
                            // chunk already in flight: CancellableSpeakerDiarization races the diarize call
                            // against the token and returns as soon as either finishes, while still
                            // observing the abandoned call's eventual outcome in the background so it can
                            // never surface as an unobserved task exception.
                            var recordingId = request.RecordingId;
                            var trackSource = track.Source;
                            var spans = await CancellableSpeakerDiarization.RunAsync(
                                token => speakerDiarizer.DiarizeAsync(
                                    prepared.FilePath,
                                    request.ExpectedSpeakerCount,
                                    resolvedThreadCount,
                                    request.SpeakerMatchThreshold,
                                    diarizationProgress,
                                    token),
                                exception =>
                                {
                                    if (exception is null)
                                    {
                                        logger.LogWarning(
                                            "Speaker identification was canceled; an in-flight chunk finished in the background for recording {RecordingId} ({Source}) and its result was discarded",
                                            recordingId,
                                            trackSource);
                                    }
                                    else
                                    {
                                        logger.LogWarning(
                                            exception,
                                            "Speaker identification was canceled; an in-flight chunk faulted in the background for recording {RecordingId} ({Source}) and its result was discarded",
                                            recordingId,
                                            trackSource);
                                    }
                                },
                                cancellationToken).ConfigureAwait(false);

                            var clusterPrefix = track.Source == TranscriptSource.Computer ? "computer" : "imported";
                            SpeakerAssigner.Assign(trackSegments, spans, track.Source, CreateClusterIdMapper(clusterPrefix));
                            logger.LogInformation(
                                "Speaker assignment for {Source} in recording {RecordingId}: {AssignedSpeakers} speaker(s) across {SegmentCount} segment(s); requested {Requested} (0 = automatic)",
                                track.Source,
                                request.RecordingId,
                                trackSegments.Select(s => s.SpeakerId).Distinct().Count(),
                                trackSegments.Count,
                                request.ExpectedSpeakerCount);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception exception)
                        {
                            var error = $"{GetSourceLabel(track.Source)} speaker identification failed: {exception.Message}";
                            errors.Add(error);
                            logger.LogWarning(
                                exception,
                                "Speaker identification failed for source {Source} in recording {RecordingId}",
                                track.Source,
                                request.RecordingId);
                        }
                    }

                    results.AddRange(trackSegments);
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
        TranscriptSpeakers.EnsureConsistent(transcript);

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

    /// <summary>
    /// Builds a closure that assigns a stable speaker id to each distinct sherpa cluster index the
    /// first time it is seen. Called by <see cref="SpeakerAssigner.Assign"/> in segment (time) order,
    /// so ids come out numbered by order of first appearance: <c>{prefix}-1</c>, <c>{prefix}-2</c>, ...
    /// </summary>
    private static Func<int, string> CreateClusterIdMapper(string prefix)
    {
        var idsByCluster = new Dictionary<int, string>();
        var nextNumber = 1;
        return cluster =>
        {
            if (!idsByCluster.TryGetValue(cluster, out var id))
            {
                id = $"{prefix}-{nextNumber++}";
                idsByCluster[cluster] = id;
            }

            return id;
        };
    }

    private sealed record SourceTrack(string Path, TranscriptSource Source);
}
