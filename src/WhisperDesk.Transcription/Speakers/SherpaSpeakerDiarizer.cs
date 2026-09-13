using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NAudio.Wave;
using SherpaOnnx;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// Speaker diarization backed by sherpa-onnx: pyannote segmentation-3.0 for voice-activity/change
/// detection plus 3D-Speaker ERes2Net embeddings. Local, offline, and only ever invoked after
/// Whisper transcription for a track has completed (never during capture).
/// </summary>
/// <remarks>
/// sherpa-onnx has no standalone segmentation entry point and its own <c>OfflineSpeakerDiarization</c>
/// clustering call cannot be interrupted mid-flight (its C API documents that the progress callback's
/// return value is ignored). To get both real multi-core use and prompt cancellation, this splits the
/// audio into fixed-size chunks, diarizes chunks in parallel (each worker owning its own native model
/// instances), computes one embedding per (chunk, local speaker) via <see cref="SpeakerEmbeddingExtractor"/>,
/// and re-clusters those embeddings globally with <see cref="SpeakerClusterer"/>. The token is checked
/// before each chunk and each embedding, so a cancel takes effect within one chunk's processing time
/// (tens of seconds) instead of waiting for the whole file.
/// </remarks>
public sealed class SherpaSpeakerDiarizer(ISpeakerModelManager models, ILogger<SherpaSpeakerDiarizer> logger) : ISpeakerDiarizer
{
    private const int SampleRate = 16_000;

    /// <summary>
    /// Measured against the owner's real ~30-minute two-person recording (docs/transcription.md):
    /// kept at sherpa's default because 0.25 was not at least 2x faster than 0.1 for the same
    /// speaker count. Not exposed in the UI per the checkpoint 8b plan.
    /// </summary>
    private const float WindowShiftRatio = 0.1f;

    /// <summary>Cap on how much audio feeds one speaker's embedding, taking its longest spans first.</summary>
    private const double MaxEmbeddingSeconds = 30d;

    /// <summary>Same-speaker spans across a chunk boundary closer together than this are healed into one.</summary>
    private static readonly TimeSpan SpanMergeGap = TimeSpan.FromSeconds(0.5);

    /// <summary>A cluster must hold at least this share of the recording's total speech to count as a real speaker.</summary>
    private const double MinSpeakerShare = 0.05;

    /// <summary>Lower bound on the mass-share floor above, regardless of how short the recording is.</summary>
    private const double MinSpeakerSecondsFloor = 1d;

    /// <summary>Upper bound on the mass-share floor above, regardless of how long the recording is.</summary>
    private const double MinSpeakerSecondsCap = 15d;

    public Task<IReadOnlyList<SpeakerSpan>> DiarizeAsync(
        string wav16kMonoPath,
        int expectedSpeakerCount,
        int threadCount,
        double matchThreshold,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wav16kMonoPath);
        if (!models.IsInstalled)
        {
            throw new FileNotFoundException("Speaker models are not installed. Download them before identifying speakers.");
        }

        return Task.Run(
            () => DiarizeCoreAsync(wav16kMonoPath, expectedSpeakerCount, threadCount, matchThreshold, progress, cancellationToken),
            cancellationToken);
    }

    private async Task<IReadOnlyList<SpeakerSpan>> DiarizeCoreAsync(
        string wav16kMonoPath,
        int expectedSpeakerCount,
        int threadCount,
        double matchThreshold,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        var samples = ReadMono16kSamples(wav16kMonoPath);
        cancellationToken.ThrowIfCancellationRequested();

        var chunks = AudioChunker.Build(samples.Length, SampleRate);
        if (chunks.Count == 0)
        {
            return [];
        }

        var workers = Math.Clamp(Math.Max(1, threadCount), 1, chunks.Count);
        var mode = expectedSpeakerCount > 0 ? $"Fixed({expectedSpeakerCount})" : $"Auto({matchThreshold:F2})";
        logger.LogInformation(
            "Speaker identification started: {DurationSeconds:F0}s audio, {ChunkCount} chunks, {Workers} workers, mode {Mode}",
            samples.Length / (double)SampleRate,
            chunks.Count,
            workers,
            mode);

        var stopwatch = Stopwatch.StartNew();
        var chunkSpeakerRecords = new List<ChunkSpeakerRecord>();
        var resultLock = new object();
        var completedChunks = 0;
        var workerInstances = new ConcurrentBag<(OfflineSpeakerDiarization Diarizer, SpeakerEmbeddingExtractor Extractor)>();

        // Each distinct thread pool thread that ends up running a chunk gets its own diarizer/embedding
        // extractor pair, created once and reused for every chunk that lands on that same thread; since
        // the chunk body below never awaits, a worker task normally stays on one thread for its whole
        // share of chunks, so this reliably yields about `workers` instances in practice. Neither native
        // type is documented thread-safe, so instances are never shared across threads.
        using var perThreadModels = new ThreadLocal<(OfflineSpeakerDiarization Diarizer, SpeakerEmbeddingExtractor Extractor)>(() =>
        {
            var pair = (new OfflineSpeakerDiarization(BuildChunkDiarizationConfig()), new SpeakerEmbeddingExtractor(BuildEmbeddingExtractorConfig()));
            workerInstances.Add(pair);
            return pair;
        });

        try
        {
            await Parallel.ForEachAsync(
                chunks,
                new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellationToken },
                (chunk, chunkToken) =>
                {
                    ProcessChunk(chunk, samples, perThreadModels, chunkSpeakerRecords, resultLock, chunkToken);
                    var completed = Interlocked.Increment(ref completedChunks);
                    progress?.Report(Math.Clamp((double)completed / chunks.Count, 0d, 1d));
                    return ValueTask.CompletedTask;
                }).ConfigureAwait(false);
        }
        finally
        {
            foreach (var (diarizer, extractor) in workerInstances)
            {
                extractor.Dispose();
                diarizer.Dispose();
            }
        }

        var exactCount = expectedSpeakerCount > 0 ? expectedSpeakerCount : (int?)null;
        var totalSpeechSeconds = chunkSpeakerRecords.Sum(record => record.SpeechSeconds);
        var minClusterWeight = Math.Clamp(MinSpeakerShare * totalSpeechSeconds, MinSpeakerSecondsFloor, MinSpeakerSecondsCap);
        var labels = SpeakerClusterer.Cluster(
            chunkSpeakerRecords.Select(record => record.Embedding).ToList(),
            chunkSpeakerRecords.Select(record => record.SpeechSeconds).ToList(),
            exactCount,
            matchThreshold,
            minClusterWeight);

        var allSpans = new List<SpeakerSpan>();
        var speakerSecondsByLabel = new Dictionary<int, double>();
        for (var i = 0; i < chunkSpeakerRecords.Count; i++)
        {
            var globalSpeaker = labels[i];
            speakerSecondsByLabel[globalSpeaker] = speakerSecondsByLabel.GetValueOrDefault(globalSpeaker) + chunkSpeakerRecords[i].SpeechSeconds;
            foreach (var span in chunkSpeakerRecords[i].Spans)
            {
                allSpans.Add(span with { Cluster = globalSpeaker });
            }
        }

        allSpans.Sort((a, b) => a.Start.CompareTo(b.Start));
        var healed = SpeakerClusterer.MergeAdjacentSameSpeakerSpans(allSpans, SpanMergeGap);

        var distinctLabels = labels.Distinct().Count();
        var speakerSeconds = speakerSecondsByLabel.OrderBy(pair => pair.Key).Select(pair => (int)Math.Round(pair.Value)).ToArray();

        logger.LogInformation(
            "Speaker identification finished in {Elapsed} with {LocalSpeakers} local -> {GlobalSpeakers} global speakers, {SpeakerSeconds}",
            stopwatch.Elapsed,
            chunkSpeakerRecords.Count,
            distinctLabels,
            speakerSeconds);

        if (exactCount is int requested &&
            (distinctLabels < requested || speakerSecondsByLabel.Values.Any(seconds => seconds < minClusterWeight)))
        {
            logger.LogWarning(
                "Speaker identification requested {Requested} speakers but only {Found} substantive speaker(s) were found",
                requested,
                speakerSecondsByLabel.Values.Count(seconds => seconds >= minClusterWeight));
        }

        return healed.ToArray();
    }

    private static void ProcessChunk(
        AudioChunker.Chunk chunk,
        float[] samples,
        ThreadLocal<(OfflineSpeakerDiarization Diarizer, SpeakerEmbeddingExtractor Extractor)> perThreadModels,
        List<ChunkSpeakerRecord> chunkSpeakerRecords,
        object resultLock,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (diarizer, extractor) = perThreadModels.Value;
        var chunkSamples = samples[chunk.StartSample..chunk.EndSample];
        var localSegments = diarizer.Process(chunkSamples);
        cancellationToken.ThrowIfCancellationRequested();

        var chunkStartSeconds = chunk.StartSample / (double)SampleRate;
        foreach (var speakerGroup in localSegments.GroupBy(segment => segment.Speaker))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var orderedSpans = speakerGroup
                .OrderByDescending(segment => segment.End - segment.Start)
                .ToList();

            var embeddingAudio = BuildEmbeddingAudio(chunkSamples, orderedSpans);
            var embedding = ComputeEmbedding(extractor, embeddingAudio);
            cancellationToken.ThrowIfCancellationRequested();

            var globalSpans = speakerGroup
                .Select(segment => new SpeakerSpan(
                    TimeSpan.FromSeconds(chunkStartSeconds + segment.Start),
                    TimeSpan.FromSeconds(chunkStartSeconds + segment.End),
                    Cluster: 0))
                .ToList();

            var speechSeconds = orderedSpans.Sum(segment => (double)segment.End - segment.Start);

            lock (resultLock)
            {
                chunkSpeakerRecords.Add(new ChunkSpeakerRecord(embedding, globalSpans, speechSeconds));
            }
        }
    }

    /// <summary>
    /// Concatenates a local speaker's longest spans first, up to <see cref="MaxEmbeddingSeconds"/> of
    /// audio, for one embedding call.
    /// </summary>
    private static float[] BuildEmbeddingAudio(float[] chunkSamples, List<OfflineSpeakerDiarizationSegment> orderedSpans)
    {
        var segments = new List<(int Start, int Length)>();
        var accumulatedSeconds = 0d;
        foreach (var span in orderedSpans)
        {
            if (accumulatedSeconds >= MaxEmbeddingSeconds)
            {
                break;
            }

            var spanSeconds = (double)span.End - span.Start;
            var takeSeconds = Math.Min(spanSeconds, MaxEmbeddingSeconds - accumulatedSeconds);
            var startSample = Math.Clamp((int)Math.Round(span.Start * SampleRate), 0, chunkSamples.Length);
            var lengthSamples = Math.Clamp((int)Math.Round(takeSeconds * SampleRate), 0, chunkSamples.Length - startSample);
            if (lengthSamples <= 0)
            {
                continue;
            }

            segments.Add((startSample, lengthSamples));
            accumulatedSeconds += lengthSamples / (double)SampleRate;
        }

        var total = segments.Sum(segment => segment.Length);
        var result = new float[total];
        var offset = 0;
        foreach (var (start, length) in segments)
        {
            Array.Copy(chunkSamples, start, result, offset, length);
            offset += length;
        }

        return result;
    }

    private static float[] ComputeEmbedding(SpeakerEmbeddingExtractor extractor, float[] audio)
    {
        using var stream = extractor.CreateStream();
        stream.AcceptWaveform(SampleRate, audio);
        stream.InputFinished();
        while (!extractor.IsReady(stream))
        {
            // Offline usage: the stream is already fully fed, so this becomes ready essentially
            // immediately once the extractor has processed it.
        }

        return L2Normalize(extractor.Compute(stream));
    }

    private static float[] L2Normalize(float[] vector)
    {
        var sumSquares = 0d;
        foreach (var value in vector)
        {
            sumSquares += (double)value * value;
        }

        var norm = Math.Sqrt(sumSquares);
        if (norm < 1e-12)
        {
            return vector;
        }

        var normalized = new float[vector.Length];
        for (var i = 0; i < vector.Length; i++)
        {
            normalized[i] = (float)(vector[i] / norm);
        }

        return normalized;
    }

    private OfflineSpeakerDiarizationConfig BuildChunkDiarizationConfig()
    {
        // Chunk-local clustering is only used to find speaker-change boundaries within the chunk;
        // the real expected-speaker-count/threshold decision happens once, globally, in
        // SpeakerClusterer after all chunks finish. NumThreads is 1 per worker: parallelism here
        // comes from running many chunks concurrently, not from ONNX Runtime intra-op threads.
        var config = new OfflineSpeakerDiarizationConfig
        {
            MinDurationOn = 0.3f,
            MinDurationOff = 0.5f,
        };
        config.Segmentation.Pyannote.Model = models.SegmentationModelPath;
        config.Segmentation.Pyannote.WindowShiftRatio = WindowShiftRatio;
        config.Segmentation.NumThreads = 1;
        config.Segmentation.Provider = "cpu";
        config.Embedding.Model = models.EmbeddingModelPath;
        config.Embedding.NumThreads = 1;
        config.Embedding.Provider = "cpu";
        config.Clustering.NumClusters = -1;
        config.Clustering.Threshold = 0.5f;
        return config;
    }

    private SpeakerEmbeddingExtractorConfig BuildEmbeddingExtractorConfig() => new()
    {
        Model = models.EmbeddingModelPath,
        NumThreads = 1,
        Provider = "cpu",
    };

    /// <summary>
    /// Reads an entire 16 kHz mono PCM16 WAV file into one float array. Bounded but linear: roughly
    /// 230 MB per hour of audio (16,000 samples/s x 4 bytes/float x 3,600 s), documented in
    /// docs/transcription.md. Chunking happens after this read; sherpa-onnx itself has no
    /// incremental-file entry point.
    /// </summary>
    private static float[] ReadMono16kSamples(string wavPath)
    {
        using var reader = new WaveFileReader(wavPath);
        if (reader.WaveFormat.SampleRate != 16_000 || reader.WaveFormat.Channels != 1)
        {
            throw new InvalidOperationException(
                $"Speaker diarization requires 16 kHz mono audio; got {reader.WaveFormat.SampleRate} Hz, {reader.WaveFormat.Channels} channel(s).");
        }

        var sampleProvider = reader.ToSampleProvider();
        var bytesPerSample = reader.WaveFormat.BitsPerSample / 8;
        var totalSamples = checked((int)(reader.Length / bytesPerSample));
        var samples = new float[totalSamples];
        var offset = 0;
        int read;
        while (offset < samples.Length && (read = sampleProvider.Read(samples.AsSpan(offset))) > 0)
        {
            offset += read;
        }

        return offset == samples.Length ? samples : samples[..offset];
    }

    private sealed record ChunkSpeakerRecord(float[] Embedding, List<SpeakerSpan> Spans, double SpeechSeconds);
}
