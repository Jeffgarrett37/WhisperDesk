using Whisper.net;

namespace WhisperDesk.Transcription.Speech;

/// <summary>
/// Runs the Silero VAD model that ships with Whisper.net over a whole preprocessed track, CPU only
/// (the model is tiny, so this is kept independent of the Vulkan/CUDA acceleration state). Runs on
/// <see cref="Task.Run(Func{object?},CancellationToken)"/> like <see cref="Speakers.SherpaSpeakerDiarizer"/>;
/// the native detection call itself cannot be interrupted mid-flight, so cancellation is only
/// observed immediately before and after it.
/// </summary>
public sealed class SileroSpeechDetector(ISpeechModelManager modelManager) : ISpeechDetector
{
    private const float Threshold = 0.5f;
    private static readonly TimeSpan MinSpeechDuration = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MinSilenceDuration = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan Padding = TimeSpan.FromMilliseconds(200);

    public async Task<IReadOnlyList<SpeechSpan>> DetectAsync(
        string preprocessedWavPath,
        int threadCount,
        CancellationToken cancellationToken = default)
    {
        var spans = await Task.Run(() => Detect(preprocessedWavPath, threadCount, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        return spans;
    }

    private SpeechSpan[] Detect(string preprocessedWavPath, int threadCount, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var samples = Mono16kSamples.Read(preprocessedWavPath);

        using var factory = WhisperVadFactory.FromPath(modelManager.ModelPath);
        using var processor = factory.CreateBuilder()
            .WithThreads(threadCount)
            .WithUseGpu(false)
            .WithThreshold(Threshold)
            .WithMinSpeechDuration(MinSpeechDuration)
            .WithMinSilenceDuration(MinSilenceDuration)
            .WithSpeechPadding(Padding)
            .Build();

        var detected = processor.DetectSpeech(samples);

        cancellationToken.ThrowIfCancellationRequested();

        var spans = new SpeechSpan[detected.Count];
        for (var i = 0; i < detected.Count; i++)
        {
            spans[i] = new SpeechSpan(detected[i].Start, detected[i].End);
        }

        return spans;
    }
}
