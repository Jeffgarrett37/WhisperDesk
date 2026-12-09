using Microsoft.Extensions.Logging;
using SherpaOnnx;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// <see cref="ISpeakerVoiceExtractor"/> backed by the sherpa-onnx 3D-Speaker embedding extractor. Runs on
/// a thread-pool thread, checks the token between embeddings (each covers at most 30 s of audio), and
/// bounds its work to <see cref="MaxTotalSeconds"/> of the speaker's longest ranges.
/// </summary>
public sealed class SherpaSpeakerVoiceExtractor(ISpeakerModelManager models, ILogger<SherpaSpeakerVoiceExtractor> logger) : ISpeakerVoiceExtractor
{
    private const int SampleRate = 16_000;

    /// <summary>Audio fed to one embedding call, matching the diarizer's per-speaker cap.</summary>
    private const double WindowSeconds = 30d;

    /// <summary>Upper bound on speech used for one voice fingerprint; more adds time, not accuracy.</summary>
    private const double MaxTotalSeconds = 180d;

    /// <summary>Ranges shorter than this are ignored; they are mostly noise or a single word.</summary>
    private const double MinRangeSeconds = 0.4d;

    /// <summary>Below this much total speech a fingerprint would be unreliable.</summary>
    private const double MinTotalSeconds = 3d;

    public Task<SpeakerVoiceCentroid?> ExtractAsync(
        string wav16kMonoPath,
        IReadOnlyList<VoiceTimeRange> ranges,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wav16kMonoPath);
        ArgumentNullException.ThrowIfNull(ranges);
        if (!models.IsInstalled)
        {
            throw new FileNotFoundException("The speaker models are not installed. Download them in Settings.");
        }

        return Task.Run(() => Extract(wav16kMonoPath, ranges, cancellationToken), cancellationToken);
    }

    private SpeakerVoiceCentroid? Extract(string path, IReadOnlyList<VoiceTimeRange> ranges, CancellationToken cancellationToken)
    {
        var samples = Speech.Mono16kSamples.Read(path);
        cancellationToken.ThrowIfCancellationRequested();

        // Longest ranges first, up to the cap, then back in time order so windows stay contiguous speech.
        var chosen = new List<(int Start, int Length)>();
        var accumulated = 0d;
        foreach (var range in ranges.Where(range => range.Duration.TotalSeconds >= MinRangeSeconds).OrderByDescending(range => range.Duration))
        {
            if (accumulated >= MaxTotalSeconds)
            {
                break;
            }

            var start = Math.Clamp((int)Math.Round(range.Start.TotalSeconds * SampleRate), 0, samples.Length);
            var length = Math.Clamp((int)Math.Round(Math.Min(range.Duration.TotalSeconds, MaxTotalSeconds - accumulated) * SampleRate), 0, samples.Length - start);
            if (length <= 0)
            {
                continue;
            }

            chosen.Add((start, length));
            accumulated += length / (double)SampleRate;
        }

        if (accumulated < MinTotalSeconds)
        {
            logger.LogInformation("Voice fingerprint skipped: only {Seconds:F1}s of speech available", accumulated);
            return null;
        }

        chosen.Sort((a, b) => a.Start.CompareTo(b.Start));
        var windows = new List<float[]>();
        var current = new List<float[]>();
        var windowSamples = (int)(WindowSeconds * SampleRate);
        var currentSamples = 0;
        foreach (var (start, length) in chosen)
        {
            var offset = 0;
            while (offset < length)
            {
                var take = Math.Min(length - offset, windowSamples - currentSamples);
                current.Add(samples.AsSpan(start + offset, take).ToArray());
                currentSamples += take;
                offset += take;

                if (currentSamples >= windowSamples)
                {
                    windows.Add(Concatenate(current));
                    current.Clear();
                    currentSamples = 0;
                }
            }
        }

        if (current.Count > 0 && currentSamples >= SampleRate)
        {
            windows.Add(Concatenate(current));
        }

        using var extractor = new SpeakerEmbeddingExtractor(new SpeakerEmbeddingExtractorConfig
        {
            Model = models.EmbeddingModelPath,
            NumThreads = 2,
            Provider = "cpu",
        });

        var embeddings = new List<float[]>();
        var weights = new List<double>();
        foreach (var window in windows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            embeddings.Add(SherpaSpeakerDiarizer.ComputeEmbedding(extractor, window));
            weights.Add(window.Length / (double)SampleRate);
        }

        var centroid = VoiceMath.WeightedCentroid(embeddings, weights);
        return centroid is null ? null : new SpeakerVoiceCentroid(centroid, weights.Sum());
    }

    private static float[] Concatenate(List<float[]> parts)
    {
        var result = new float[parts.Sum(part => part.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            Array.Copy(part, 0, result, offset, part.Length);
            offset += part.Length;
        }

        return result;
    }
}
