using Microsoft.Extensions.Logging;
using Whisper.net;
using Whisper.net.LibraryLoader;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Speakers;
using WhisperDesk.Transcription.Speech;

namespace WhisperDesk.Transcription;

public sealed class WhisperNetTranscriptionEngine(
    IModelManager modelManager,
    AudioTranscriptionPreprocessor preprocessor,
    RecordingStateMachine recordingStateMachine,
    IAccelerationManager acceleration,
    INativeLogBridge nativeLogBridge,
    ISpeakerDiarizer speakerDiarizer,
    ISpeechModelManager speechModelManager,
    ISpeechDetector speechDetector,
    ILogger<WhisperNetTranscriptionEngine> logger) : ITranscriptionEngine
{
    private const int SpeechSampleRate = 16_000;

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
        // One catch around the whole body so a cancel at any point (before the first track, during
        // the model load, between tracks, or inside one) is logged exactly once.
        try
        {
            return await TranscribeTracksAsync(request, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("Transcription canceled for recording {RecordingId}", request.RecordingId);
            throw;
        }
    }

    private async Task<Transcript> TranscribeTracksAsync(
        TranscriptionRequest request,
        IProgress<TranscriptionProgress>? progress,
        CancellationToken cancellationToken)
    {
        var tracks = CreateTrackList(request);
        if (tracks.Count == 0)
        {
            throw new FileNotFoundException("No source audio track is available for transcription.");
        }

        // Times the whole transcription (model load, every track, speaker identification) for the
        // "Done · 5m 09s in 48s on Vulkan" status chip.
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        string? usedBackend = null;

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
            usedBackend = ComputeBackendLabel.From(RuntimeOptions.LoadedLibrary);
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

                    // Raw VAD spans (for the TranscriptCleaner blocklist below, which needs to know
                    // exactly where the VAD heard speech) and the padded/merged/capped regions actually
                    // fed to Whisper. Both stay null when the model is not installed or detection fails,
                    // which is the ungated fallback: transcribe the whole track as before.
                    IReadOnlyList<SpeechSpan>? rawSpeechSpans = null;
                    IReadOnlyList<SpeechSpan>? speechRegions = null;
                    if (speechModelManager.IsInstalled)
                    {
                        progress?.Report(new TranscriptionProgress(
                            index + 1,
                            tracks.Count,
                            track.Source,
                            TimeSpan.Zero,
                            prepared.Duration,
                            $"Detecting speech in {GetSourceLabel(track.Source)} audio"));

                        try
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var detected = await speechDetector.DetectAsync(prepared.FilePath, resolvedThreadCount, cancellationToken)
                                .ConfigureAwait(false);
                            var regions = SpeechRegions.Build(detected, prepared.Duration, SpeechRegionOptions.Default);
                            var speechSeconds = detected.Sum(span => span.Duration.TotalSeconds);
                            logger.LogInformation(
                                "Speech detection for {Source} in recording {RecordingId}: {RegionCount} region(s), {SpeechSeconds:F1}/{TrackSeconds:F1} speech second(s)",
                                track.Source,
                                request.RecordingId,
                                regions.Count,
                                speechSeconds,
                                prepared.Duration.TotalSeconds);
                            rawSpeechSpans = detected;
                            speechRegions = regions;
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception exception)
                        {
                            var error = $"{GetSourceLabel(track.Source)} speech detection failed: {exception.Message}";
                            errors.Add(error);
                            logger.LogWarning(
                                exception,
                                "Speech detection failed for source {Source} in recording {RecordingId}; transcribing ungated",
                                track.Source,
                                request.RecordingId);
                        }
                    }

                    var builder = factory.CreateBuilder()
                        .WithThreads(resolvedThreadCount)
                        .WithNoContext();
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
                    if (speechRegions is not null)
                    {
                        if (speechRegions.Count == 0)
                        {
                            logger.LogInformation(
                                "No speech detected for {Source} in recording {RecordingId}; zero segments produced",
                                track.Source,
                                request.RecordingId);
                        }
                        else
                        {
                            // Loaded once per track and left to go out of scope (this `if` block) before
                            // the diarization step below runs, so peak memory stays bounded to one track's
                            // worth of 16 kHz mono float samples at a time.
                            var samples = Mono16kSamples.Read(prepared.FilePath);
                            foreach (var region in speechRegions)
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                var startSample = Math.Clamp((int)Math.Round(region.Start.TotalSeconds * SpeechSampleRate), 0, samples.Length);
                                var lengthSamples = Math.Clamp((int)Math.Round(region.Duration.TotalSeconds * SpeechSampleRate), 0, samples.Length - startSample);
                                if (lengthSamples <= 0)
                                {
                                    continue;
                                }

                                await foreach (var segment in processor.ProcessAsync(samples.AsMemory(startSample, lengthSamples), cancellationToken).ConfigureAwait(false))
                                {
                                    cancellationToken.ThrowIfCancellationRequested();
                                    var text = segment.Text.Trim();
                                    if (text.Length == 0)
                                    {
                                        continue;
                                    }

                                    var absoluteEnd = region.Start + segment.End;
                                    trackSegments.Add(new TranscriptSegment
                                    {
                                        Id = Guid.NewGuid().ToString("N"),
                                        Source = track.Source,
                                        Start = region.Start + segment.Start,
                                        End = absoluteEnd,
                                        OriginalText = text,
                                        Text = text,
                                        SpeakerId = track.Source == TranscriptSource.You ? "you" : null,
                                    });
                                    progress?.Report(new TranscriptionProgress(
                                        index + 1,
                                        tracks.Count,
                                        track.Source,
                                        absoluteEnd,
                                        prepared.Duration,
                                        $"Transcribing {GetSourceLabel(track.Source)} audio"));
                                }
                            }
                        }
                    }
                    else
                    {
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
                    }

                    logger.LogInformation(
                        "Transcription source {Source} completed for recording {RecordingId}",
                        track.Source,
                        request.RecordingId);

                    trackSegments = TranscriptCleaner.Clean(trackSegments, rawSpeechSpans, out var cleanReport).ToList();
                    logger.LogInformation(
                        "Transcript cleanup for {Source} in recording {RecordingId}: {Stubs} stub(s), {Duplicates} duplicate(s), {Repeats} repeat(s), {SilencePhrases} silence phrase(s) dropped ({TotalDropped} total)",
                        track.Source,
                        request.RecordingId,
                        cleanReport.Stubs,
                        cleanReport.Duplicates,
                        cleanReport.Repeats,
                        cleanReport.SilencePhrases,
                        cleanReport.Dropped);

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
                            var clusterPrefix = track.Source == TranscriptSource.Computer ? "computer" : "imported";
                            if (SingleSpeakerAssignment.Applies(request.ExpectedSpeakerCount))
                            {
                                // One speaker requested: nothing to tell apart, so skip the (slow)
                                // diarization and put every segment on the first cluster.
                                logger.LogInformation(
                                    "Speaker identification skipped for {Source}: 1 speaker requested",
                                    track.Source);
                                SingleSpeakerAssignment.Assign(trackSegments, track.Source, CreateClusterIdMapper(clusterPrefix));
                                LogSpeakerAssignment(request, track.Source, trackSegments);
                            }
                            else
                            {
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

                                SpeakerAssigner.Assign(trackSegments, spans, track.Source, CreateClusterIdMapper(clusterPrefix));
                                LogSpeakerAssignment(request, track.Source, trackSegments);
                            }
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
                    // Logged once by TranscribeCoreAsync.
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
            TranscriptionElapsedMs = stopwatch.ElapsedMilliseconds,
            ComputeBackend = usedBackend,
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

    private void LogSpeakerAssignment(TranscriptionRequest request, TranscriptSource source, List<TranscriptSegment> trackSegments) =>
        logger.LogInformation(
            "Speaker assignment for {Source} in recording {RecordingId}: {AssignedSpeakers} speaker(s) across {SegmentCount} segment(s); requested {Requested} (0 = automatic)",
            source,
            request.RecordingId,
            trackSegments.Select(s => s.SpeakerId).Distinct().Count(),
            trackSegments.Count,
            request.ExpectedSpeakerCount);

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
