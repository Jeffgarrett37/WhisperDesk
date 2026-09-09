using NAudio.Extras;
using NAudio.Wave;

namespace WhisperDesk.Audio.Capture;

internal sealed class RealtimeSourceWriter : IDisposable
{
    public const int SampleRate = 48_000;
    public const int Channels = 2;

    private static readonly WaveFormat TargetFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);
    private readonly RealtimeCaptureMixer mixer = new(TargetFormat, TimeSpan.FromMilliseconds(50));
    private readonly CaptureMixerInput sourceInput;
    private readonly CaptureMixerInput timelineAnchor;
    private readonly WaveFileWriter writer;
    private readonly float[] buffer = new float[SampleRate * Channels / 10];
    private readonly float[] silence = new float[SampleRate * Channels / 10];
    private readonly PeakTrackingSampleProvider meter;
    private readonly int bufferPressureThresholdFrames;
    private bool disposed;
    private int bufferPressureDetected;

    public RealtimeSourceWriter(WaveFormat sourceFormat, string filePath)
    {
        timelineAnchor = mixer.AddInput(TargetFormat, bufferDuration: TimeSpan.FromSeconds(1));
        PeakTrackingSampleProvider? createdMeter = null;
        sourceInput = mixer.AddInput(
            sourceFormat,
            provider => createdMeter = new PeakTrackingSampleProvider(provider),
            TimeSpan.FromSeconds(4));
        meter = createdMeter ?? throw new InvalidOperationException("The source meter could not be created.");
        bufferPressureThresholdFrames = sourceFormat.SampleRate * 3;
        writer = new WaveFileWriter(filePath, TargetFormat);
    }

    public static WaveFormat WorkingFormat => TargetFormat;

    public long FramesWritten { get; private set; }

    public float Level => meter.Peak;

    public void Start()
    {
        mixer.Start();
        Span<byte> anchorFrame = stackalloc byte[Channels * sizeof(float)];
        timelineAnchor.AddSamples(anchorFrame);
    }

    public void AddSamples(ReadOnlySpan<byte> samples)
    {
        sourceInput.AddSamples(samples);
        if (sourceInput.BufferedFrames >= bufferPressureThresholdFrames)
        {
            Interlocked.Exchange(ref bufferPressureDetected, 1);
        }
    }

    public bool ConsumeBufferPressureAlert() => Interlocked.Exchange(ref bufferPressureDetected, 0) != 0;

    public void DrainUpTo(long targetFrames)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        while (FramesWritten < targetFrames)
        {
            var remainingSamples = checked((targetFrames - FramesWritten) * Channels);
            var requested = (int)Math.Min(buffer.Length, remainingSamples);
            var read = mixer.Read(buffer, 0, requested);
            if (read <= 0)
            {
                return;
            }

            var alignedRead = read - (read % Channels);
            if (alignedRead == 0)
            {
                return;
            }

            writer.WriteSamples(buffer, 0, alignedRead);
            FramesWritten += alignedRead / Channels;
        }
    }

    public void CompleteTo(long targetFrames)
    {
        DrainUpTo(targetFrames);
        while (FramesWritten < targetFrames)
        {
            var remainingSamples = checked((targetFrames - FramesWritten) * Channels);
            var count = (int)Math.Min(silence.Length, remainingSamples);
            writer.WriteSamples(silence, 0, count);
            FramesWritten += count / Channels;
        }

        writer.Flush();
    }

    public void Flush() => writer.Flush();

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        writer.Dispose();
    }
}
