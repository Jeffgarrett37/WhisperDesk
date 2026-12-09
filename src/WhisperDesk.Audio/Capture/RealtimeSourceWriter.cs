using System.Diagnostics;
using NAudio.Extras;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace WhisperDesk.Audio.Capture;

internal sealed class RealtimeSourceWriter : IDisposable
{
    public const int SampleRate = 48_000;
    public const int Channels = 2;

    /// <summary>
    /// The longest recording or import. A WAV data chunk is limited to 4 GiB (uint.MaxValue bytes) and
    /// 3 hours of the working format (48 kHz, stereo, 32-bit float) is about 4.15e9 bytes, safely under it.
    /// </summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(3);

    private static readonly WaveFormat TargetFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);
    private readonly RealtimeCaptureMixer mixer = new(TargetFormat, TimeSpan.FromMilliseconds(50));
    // RealtimeCaptureMixer.Output is declared ISampleProvider but is the MixingSampleProvider that
    // AddInput adds each (tapped) input to; it is the only place an input can be removed from.
    private readonly MixingSampleProvider mixerOutput;
    private readonly CaptureMixerInput timelineAnchor;
    private readonly WaveFileWriter writer;
    private readonly float[] buffer = new float[SampleRate * Channels / 10];
    private readonly float[] silence = new float[SampleRate * Channels / 10];
    private readonly object retiredGate = new();
    private readonly List<RetiredBinding> retired = [];
    private SourceBinding binding;
    private bool disposed;
    private int bufferPressureDetected;

    public RealtimeSourceWriter(WaveFormat sourceFormat, string filePath)
    {
        mixerOutput = (MixingSampleProvider)mixer.Output;
        timelineAnchor = mixer.AddInput(TargetFormat, bufferDuration: TimeSpan.FromSeconds(1));
        binding = CreateBinding(sourceFormat);
        writer = new WaveFileWriter(filePath, TargetFormat);
    }

    /// <summary>
    /// The capture side of one endpoint: the optional stereo fold-down, the mixer input that resamples
    /// to the working format, and the level meter. Replaced as a unit by <see cref="Rebind"/>.
    /// </summary>
    private sealed class SourceBinding(
        WaveFormat sourceFormat,
        CaptureChannelDownmixer? downmixer,
        CaptureMixerInput input,
        PeakTrackingSampleProvider meter,
        WaveFormat mixerInputFormat,
        int bufferPressureThresholdFrames)
    {
        public WaveFormat SourceFormat { get; } = sourceFormat;

        public CaptureChannelDownmixer? Downmixer { get; } = downmixer;

        public CaptureMixerInput Input { get; } = input;

        public PeakTrackingSampleProvider Meter { get; } = meter;

        public WaveFormat MixerInputFormat { get; } = mixerInputFormat;

        public int BufferPressureThresholdFrames { get; } = bufferPressureThresholdFrames;
    }

    /// <summary>A replaced binding whose mixer input is still playing out its last buffered audio.</summary>
    private sealed record RetiredBinding(SourceBinding Binding, long RetiredAtTimestamp);

    /// <summary>
    /// How long a replaced input may stay in the mixer if its buffer never reaches empty. Normally it
    /// drains within tens of milliseconds; this only bounds the pathological case.
    /// </summary>
    private static readonly TimeSpan RetiredInputMaxAge = TimeSpan.FromSeconds(2);

    private SourceBinding CreateBinding(WaveFormat sourceFormat, SourceBinding? reusable = null)
    {
        // A source wider than the stereo working format (a four-channel microphone array, a
        // surround endpoint captured through loopback) is folded down here: the mixer input
        // only adapts a matching channel count or mono-to-stereo.
        var downmixer = CaptureChannelDownmixer.IsRequired(sourceFormat) ? new CaptureChannelDownmixer(sourceFormat) : null;
        var mixerInputFormat = downmixer?.OutputFormat ?? sourceFormat;
        if (reusable is not null && SameCaptureFormat(reusable.SourceFormat, sourceFormat))
        {
            // The same format as before (the usual reconnect of one device): keep the mixer input and
            // meter rather than adding another. Only the fold-down is fresh, so a half frame carried
            // over from the old stream can never misalign the new one.
            return new SourceBinding(sourceFormat, downmixer, reusable.Input, reusable.Meter, mixerInputFormat, reusable.BufferPressureThresholdFrames);
        }

        PeakTrackingSampleProvider? createdMeter = null;
        var input = mixer.AddInput(
            mixerInputFormat,
            provider => createdMeter = new PeakTrackingSampleProvider(provider),
            TimeSpan.FromSeconds(4));
        var meter = createdMeter ?? throw new InvalidOperationException("The source meter could not be created.");
        return new SourceBinding(sourceFormat, downmixer, input, meter, mixerInputFormat, sourceFormat.SampleRate * 3);
    }

    private static bool SameCaptureFormat(WaveFormat left, WaveFormat right) =>
        left.SampleRate == right.SampleRate
        && left.Channels == right.Channels
        && left.BitsPerSample == right.BitsPerSample
        && left.Encoding == right.Encoding
        && (left as WaveFormatExtensible)?.ChannelMask == (right as WaveFormatExtensible)?.ChannelMask;

    public static WaveFormat WorkingFormat => TargetFormat;

    /// <summary>Inputs currently feeding the mixer's output (the timeline anchor, the live one, any still draining). Diagnostics and tests.</summary>
    internal int MixerInputCount => mixerOutput.MixerInputs.Count();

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
    /// input is retired: it stays in the mixer only until its buffer has drained (the pump removes it,
    /// see <see cref="ReapRetiredInputs"/>), so a long recording with many switches or reconnects never
    /// accumulates inputs (the mixer throws at 1024). When the new endpoint has the same capture format
    /// the existing input is simply reused. The stopwatch-paced pump keeps the track on the shared
    /// timeline, so the time between the old endpoint's last packet and the new one's first is written
    /// as silence.
    /// The new endpoint may differ in sample rate or channel count. Call only after the old recorder
    /// has stopped delivering and before the new one starts, so no packet is added concurrently.
    /// </summary>
    public void Rebind(WaveFormat newSourceFormat)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var old = Volatile.Read(ref binding);
        var created = CreateBinding(newSourceFormat, old);
        Volatile.Write(ref binding, created);
        if (!ReferenceEquals(created.Input, old.Input))
        {
            lock (retiredGate)
            {
                retired.Add(new RetiredBinding(old, Stopwatch.GetTimestamp()));
            }
        }
    }

    /// <summary>
    /// Runs on the pump thread, just before it reads the mixer. Removes the exact provider that
    /// <c>AddInput</c> added to <c>Output</c> (the metering tap, not the <see cref="CaptureMixerInput"/>
    /// itself) once the retired input has played out its buffer. The old recorder has already stopped
    /// when <see cref="Rebind"/> ran, so nothing more arrives; the cost of removing it is at most the
    /// resampler's few-sample tail. <c>RealtimeCaptureMixer</c> also keeps a private list of every input
    /// for first-sample anchoring; the anchor input has long been anchored, so a stale entry there
    /// cannot block or skew the output (covered by a test).
    /// </summary>
    private void ReapRetiredInputs()
    {
        lock (retiredGate)
        {
            for (var index = retired.Count - 1; index >= 0; index--)
            {
                var entry = retired[index];
                var expired = Stopwatch.GetElapsedTime(entry.RetiredAtTimestamp) >= RetiredInputMaxAge;
                if (entry.Binding.Input.BufferedFrames == 0 || expired)
                {
                    mixerOutput.RemoveMixerInput(entry.Binding.Meter);
                    retired.RemoveAt(index);
                }
            }
        }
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
        ReapRetiredInputs();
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
