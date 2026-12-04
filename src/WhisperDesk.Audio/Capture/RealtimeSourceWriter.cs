using NAudio.Extras;
using NAudio.Wave;

namespace WhisperDesk.Audio.Capture;

internal sealed class RealtimeSourceWriter : IDisposable
{
    public const int SampleRate = 48_000;
    public const int Channels = 2;

    private static readonly WaveFormat TargetFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);
    private readonly RealtimeCaptureMixer mixer = new(TargetFormat, TimeSpan.FromMilliseconds(50));
    private readonly CaptureMixerInput timelineAnchor;
    private readonly WaveFileWriter writer;
    private readonly float[] buffer = new float[SampleRate * Channels / 10];
    private readonly float[] silence = new float[SampleRate * Channels / 10];
    private SourceBinding binding;
    private bool disposed;
    private int bufferPressureDetected;

    public RealtimeSourceWriter(WaveFormat sourceFormat, string filePath)
    {
        timelineAnchor = mixer.AddInput(TargetFormat, bufferDuration: TimeSpan.FromSeconds(1));
        binding = CreateBinding(sourceFormat);
        writer = new WaveFileWriter(filePath, TargetFormat);
    }

    /// <summary>
    /// The capture side of one endpoint: the optional stereo fold-down, the mixer input that resamples
    /// to the working format, and the level meter. Replaced as a unit by <see cref="Rebind"/>.
    /// </summary>
    private sealed class SourceBinding(
        CaptureChannelDownmixer? downmixer,
        CaptureMixerInput input,
        PeakTrackingSampleProvider meter,
        WaveFormat mixerInputFormat,
        int bufferPressureThresholdFrames)
    {
        public CaptureChannelDownmixer? Downmixer { get; } = downmixer;

        public CaptureMixerInput Input { get; } = input;

        public PeakTrackingSampleProvider Meter { get; } = meter;

        public WaveFormat MixerInputFormat { get; } = mixerInputFormat;

        public int BufferPressureThresholdFrames { get; } = bufferPressureThresholdFrames;
    }

    private SourceBinding CreateBinding(WaveFormat sourceFormat)
    {
        // A source wider than the stereo working format (a four-channel microphone array, a
        // surround endpoint captured through loopback) is folded down here: the mixer input
        // only adapts a matching channel count or mono-to-stereo.
        var downmixer = CaptureChannelDownmixer.IsRequired(sourceFormat) ? new CaptureChannelDownmixer(sourceFormat) : null;
        var mixerInputFormat = downmixer?.OutputFormat ?? sourceFormat;
        PeakTrackingSampleProvider? createdMeter = null;
        var input = mixer.AddInput(
            mixerInputFormat,
            provider => createdMeter = new PeakTrackingSampleProvider(provider),
            TimeSpan.FromSeconds(4));
        var meter = createdMeter ?? throw new InvalidOperationException("The source meter could not be created.");
        return new SourceBinding(downmixer, input, meter, mixerInputFormat, sourceFormat.SampleRate * 3);
    }

    public static WaveFormat WorkingFormat => TargetFormat;

    /// <summary>
    /// The format actually fed to the mixer input: the capture format itself, or the stereo
    /// fold-down of it when the source is wider than the working format.
    /// </summary>
    public WaveFormat MixerInputFormat => Volatile.Read(ref binding).MixerInputFormat;

    public long FramesWritten { get; private set; }

    public float Level => Volatile.Read(ref binding).Meter.Peak;

    public void Start()
    {
        mixer.Start();
        Span<byte> anchorFrame = stackalloc byte[Channels * sizeof(float)];
        timelineAnchor.AddSamples(anchorFrame);
    }

    /// <summary>
    /// Points the writer at a new capture endpoint without touching the WAV file or the clock. The old
    /// input simply runs dry; the stopwatch-paced pump keeps the track on the shared timeline, so the
    /// time between the old endpoint's last packet and the new one's first is written as silence.
    /// The new endpoint may differ in sample rate or channel count. Call only after the old recorder
    /// has stopped delivering and before the new one starts, so no packet is added concurrently.
    /// </summary>
    public void Rebind(WaveFormat newSourceFormat)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        Volatile.Write(ref binding, CreateBinding(newSourceFormat));
    }

    public void AddSamples(ReadOnlySpan<byte> samples)
    {
        var current = Volatile.Read(ref binding);
        if (current.Downmixer is not null)
        {
            samples = current.Downmixer.Convert(samples);
            if (samples.IsEmpty)
            {
                // A packet that did not even hold one whole frame is carried over, not dropped.
                return;
            }
        }

        current.Input.AddSamples(samples);
        if (current.Input.BufferedFrames >= current.BufferPressureThresholdFrames)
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
