using NAudio.Wave;
using SherpaOnnx;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// Speaker diarization backed by sherpa-onnx: pyannote segmentation-3.0 for voice-activity/change
/// detection plus 3D-Speaker ERes2Net embeddings and fast clustering. Local, offline, and only ever
/// invoked after Whisper transcription for a track has completed (never during capture).
/// </summary>
public sealed class SherpaSpeakerDiarizer(ISpeakerModelManager models) : ISpeakerDiarizer
{
    public Task<IReadOnlyList<SpeakerSpan>> DiarizeAsync(
        string wav16kMonoPath,
        int expectedSpeakerCount,
        int threadCount,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wav16kMonoPath);
        if (!models.IsInstalled)
        {
            throw new FileNotFoundException("Speaker models are not installed. Download them before identifying speakers.");
        }

        return Task.Run(
            () => (IReadOnlyList<SpeakerSpan>)DiarizeCore(wav16kMonoPath, expectedSpeakerCount, threadCount, progress, cancellationToken),
            cancellationToken);
    }

    private SpeakerSpan[] DiarizeCore(
        string wav16kMonoPath,
        int expectedSpeakerCount,
        int threadCount,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        var samples = ReadMono16kSamples(wav16kMonoPath);
        cancellationToken.ThrowIfCancellationRequested();

        var resolvedThreads = Math.Max(1, threadCount);
        var config = new OfflineSpeakerDiarizationConfig
        {
            MinDurationOn = 0.3f,
            MinDurationOff = 0.5f,
        };
        config.Segmentation.Pyannote.Model = models.SegmentationModelPath;
        config.Segmentation.Pyannote.WindowShiftRatio = 0.1f;
        config.Segmentation.NumThreads = resolvedThreads;
        config.Segmentation.Provider = "cpu";
        config.Embedding.Model = models.EmbeddingModelPath;
        config.Embedding.NumThreads = resolvedThreads;
        config.Embedding.Provider = "cpu";
        config.Clustering.NumClusters = expectedSpeakerCount > 0 ? expectedSpeakerCount : -1;
        config.Clustering.Threshold = 0.5f;

        using var diarization = new OfflineSpeakerDiarization(config);

        cancellationToken.ThrowIfCancellationRequested();

        // Kept in a local so the reference stays alive for the duration of the native call: it is
        // marshalled to unmanaged code, and an inline lambda argument could otherwise be collected
        // by the GC mid-run. The native C API documents that the callback's return value is ignored,
        // so cancellation cannot abort the call already in progress; we only check the token before
        // and immediately after it returns.
        OfflineSpeakerDiarizationProgressCallback callback = (done, total, _) =>
        {
            if (total > 0)
            {
                progress?.Report(Math.Clamp((double)done / total, 0d, 1d));
            }

            return 0;
        };

        var segments = diarization.ProcessWithCallback(samples, callback, IntPtr.Zero);
        cancellationToken.ThrowIfCancellationRequested();

        return segments
            .Select(segment => new SpeakerSpan(
                TimeSpan.FromSeconds(segment.Start),
                TimeSpan.FromSeconds(segment.End),
                segment.Speaker))
            .OrderBy(span => span.Start)
            .ToArray();
    }

    /// <summary>
    /// Reads an entire 16 kHz mono PCM16 WAV file into one float array for sherpa-onnx's
    /// <c>Process</c>/<c>ProcessWithCallback</c>, which require the whole utterance up front and
    /// cannot be chunked without breaking clustering. This is bounded but linear: roughly 230 MB per
    /// hour of audio (16,000 samples/s x 4 bytes/float x 3,600 s), documented in docs/transcription.md.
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
}
