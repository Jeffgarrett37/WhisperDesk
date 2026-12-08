using NAudio.Wave;

namespace WhisperDesk.Audio.Playback;

/// <summary>
/// A pitch-preserving time stretcher for speech playback, written in-house (WSOLA: waveform-similarity
/// overlap-add) so no third-party DSP package is needed.
/// </summary>
/// <remarks>
/// <para>
/// Output is built from 25 ms Hann-windowed frames overlapped by 50 % (12.5 ms synthesis hop). Each
/// frame is read from the source at an analysis hop of <c>12.5 ms x rate</c>, but its exact start is
/// searched within +/-6 ms of that nominal position for the offset whose waveform best continues the
/// previous frame (normalised cross-correlation on a mono mix), so the overlap-add stays phase
/// coherent. The Hann windows at 50 % overlap sum to exactly one, so no gain correction is needed.
/// </para>
/// <para>
/// A rate of exactly 1.0 is a bit-exact passthrough of the source. Changing the rate while playing
/// hands over cleanly: leaving passthrough starts a fresh stretch at the next unread source frame, and
/// returning to it first plays out the stretcher's already-buffered frames.
/// </para>
/// <para>
/// Reads, <see cref="Rate"/> changes and <see cref="Seek"/> are serialised by one lock, so the audio
/// thread can read while the UI thread changes the rate or seeks.
/// </para>
/// </remarks>
public sealed class TimeStretchSampleProvider : ISampleProvider
{
    /// <summary>Frame length in seconds (25 ms).</summary>
    public const double FrameSeconds = 0.025;

    /// <summary>How far, in seconds either side of the nominal analysis position, the best-matching start is searched (6 ms, a 12 ms window).</summary>
    public const double SearchRadiusSeconds = 0.006;

    private const double PassthroughTolerance = 1e-9;

    private readonly ISampleProvider source;
    private readonly int channels;
    private readonly int frameLength;
    private readonly int hop;
    private readonly int searchRadius;
    private readonly float[] window;
    private readonly object gate = new();

    // Scratch used by the similarity search.
    private readonly float[] reference;
    private float[] candidateMono;

    // Output of the current hop, drained by Read.
    private readonly float[] output;
    private int outputPosition;
    private int outputLength;

    // Source frames not yet released. Frame f (counted from the last reset) lives at
    // input[(f - inputBase) * channels].
    private float[] input;
    private long inputBase;
    private int inputFrames;

    // Frames handed back from the stretcher when it returns to passthrough, played before the source.
    private float[] drain = [];
    private int drainPosition;

    private double rate = 1.0;
    private bool passthrough = true;
    private bool started;
    private bool finished;
    private bool sourceEnded;
    private long sourceTotalFrames;
    private long previousStart;
    private double target;
    private readonly float[] tail;

    public TimeStretchSampleProvider(ISampleProvider source, double rate = 1.0)
    {
        ArgumentNullException.ThrowIfNull(source);
        this.source = source;
        channels = source.WaveFormat.Channels;
        var sampleRate = source.WaveFormat.SampleRate;
        frameLength = Math.Max(4, (int)Math.Round(FrameSeconds * sampleRate) & ~1);
        hop = frameLength / 2;
        searchRadius = Math.Max(1, (int)Math.Round(SearchRadiusSeconds * sampleRate));

        window = new float[frameLength];
        for (var i = 0; i < frameLength; i++)
        {
            window[i] = (float)(0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / frameLength)));
        }

        reference = new float[hop];
        candidateMono = new float[(2 * searchRadius) + hop + 1];
        output = new float[hop * channels];
        tail = new float[hop * channels];
        input = new float[(frameLength + (2 * searchRadius) + (4 * hop)) * channels];
        Rate = rate;
    }

    public WaveFormat WaveFormat => source.WaveFormat;

    /// <summary>
    /// Playback speed: 1.0 is real time, 2.0 twice as fast. Clamped to 0.5-4.0. Safe to change from
    /// any thread while another thread is reading.
    /// </summary>
    public double Rate
    {
        get
        {
            lock (gate)
            {
                return rate;
            }
        }

        set
        {
            lock (gate)
            {
                rate = Math.Clamp(value, 0.5, 4.0);
            }
        }
    }

    /// <summary>
    /// Runs <paramref name="moveSource"/> (the caller's seek of the underlying source) while no read is
    /// in progress, then discards all overlap and buffered state so the next read starts cleanly at the
    /// new position.
    /// </summary>
    public void Seek(Action moveSource)
    {
        ArgumentNullException.ThrowIfNull(moveSource);
        lock (gate)
        {
            moveSource();
            ResetStream();
            drain = [];
            drainPosition = 0;
            outputPosition = 0;
            outputLength = 0;
        }
    }

    public int Read(Span<float> buffer)
    {
        lock (gate)
        {
            var wantPassthrough = Math.Abs(rate - 1.0) < PassthroughTolerance;
            if (wantPassthrough && !passthrough)
            {
                EnterPassthrough();
            }
            else if (!wantPassthrough && passthrough)
            {
                EnterStretch();
            }

            return wantPassthrough ? ReadPassthrough(buffer) : ReadStretched(buffer);
        }
    }

    // ---- Passthrough -----------------------------------------------------------------------------

    private int ReadPassthrough(Span<float> buffer)
    {
        var written = DrainOutput(buffer);

        var drainSamples = drain.Length - drainPosition;
        if (drainSamples > 0 && written < buffer.Length)
        {
            var count = Math.Min(drainSamples, buffer.Length - written);
            drain.AsSpan(drainPosition, count).CopyTo(buffer[written..]);
            drainPosition += count;
            written += count;
            if (drainPosition >= drain.Length)
            {
                drain = [];
                drainPosition = 0;
            }
        }

        if (written < buffer.Length)
        {
            written += source.Read(buffer[written..]);
        }

        return written;
    }

    private void EnterPassthrough()
    {
        // Frames from the end of the last chosen frame's first half onward are the stream's next
        // unplayed audio: the part of the current hop still in `output` finishes that first half.
        if (started)
        {
            var from = previousStart + hop;
            var limit = sourceEnded ? Math.Min(sourceTotalFrames, inputBase + inputFrames) : inputBase + inputFrames;
            var firstFrame = Math.Max(from, inputBase);
            var count = (int)Math.Max(0, limit - firstFrame);
            if (count > 0)
            {
                drain = new float[count * channels];
                Array.Copy(input, (int)(firstFrame - inputBase) * channels, drain, 0, count * channels);
                drainPosition = 0;
            }
        }

        ResetStream();
        passthrough = true;
    }

    private void EnterStretch()
    {
        ResetStream();
        outputPosition = 0;
        outputLength = 0;

        // Anything handed back earlier is simply the first source frames of the new stretch.
        if (drain.Length > drainPosition)
        {
            var samples = drain.Length - drainPosition;
            EnsureCapacity((samples / channels) + 1);
            Array.Copy(drain, drainPosition, input, 0, samples);
            inputFrames = samples / channels;
        }

        drain = [];
        drainPosition = 0;
        passthrough = false;
    }

    // ---- WSOLA -------------------------------------------------------------------------------------

    private int ReadStretched(Span<float> buffer)
    {
        var written = DrainOutput(buffer);
        while (written < buffer.Length)
        {
            if (finished || !GenerateHop())
            {
                break;
            }

            written += DrainOutput(buffer[written..]);
        }

        return written;
    }

    private int DrainOutput(Span<float> buffer)
    {
        var available = outputLength - outputPosition;
        if (available <= 0 || buffer.IsEmpty)
        {
            return 0;
        }

        var count = Math.Min(available, buffer.Length);
        output.AsSpan(outputPosition, count).CopyTo(buffer);
        outputPosition += count;
        return count;
    }

    private void ResetStream()
    {
        inputBase = 0;
        inputFrames = 0;
        started = false;
        finished = false;
        sourceEnded = false;
        sourceTotalFrames = 0;
        previousStart = 0;
        target = 0;
        Array.Clear(tail);
    }

    /// <summary>Produces the next synthesis hop into <see cref="output"/>; false when the stream is exhausted.</summary>
    private bool GenerateHop()
    {
        if (!started)
        {
            EnsureFrames(frameLength);
            if (sourceEnded && sourceTotalFrames == 0)
            {
                finished = true;
                return false;
            }

            // The first frame has nothing to cross-fade with: play its first half unwindowed so the
            // stream does not fade in.
            Array.Copy(input, 0, output, 0, hop * channels);
            StoreTail(0);
            previousStart = 0;
            target = hop * rate;
            started = true;
            outputPosition = 0;
            outputLength = hop * channels;
            return true;
        }

        if (sourceEnded && target >= sourceTotalFrames)
        {
            // Past the end of the source: flush the faded-out second half of the last frame once.
            Array.Copy(tail, output, tail.Length);
            outputPosition = 0;
            outputLength = tail.Length;
            finished = true;
            return true;
        }

        var nominal = (long)Math.Round(target);
        var low = Math.Max(0, nominal - searchRadius);
        var high = nominal + searchRadius;
        DiscardBefore(Math.Min(low, previousStart + hop));
        EnsureFrames(high + frameLength);

        var start = FindBestStart(nominal, low, high);

        var firstIndex = (int)(start - inputBase) * channels;
        for (var i = 0; i < hop; i++)
        {
            var weight = window[i];
            for (var channel = 0; channel < channels; channel++)
            {
                var index = (i * channels) + channel;
                output[index] = tail[index] + (input[firstIndex + index] * weight);
            }
        }

        StoreTail(firstIndex);
        previousStart = start;
        target += hop * rate;
        outputPosition = 0;
        outputLength = hop * channels;
        return true;
    }

    /// <summary>Saves the windowed second half of the frame that starts at input sample <paramref name="firstIndex"/>.</summary>
    private void StoreTail(int firstIndex)
    {
        for (var i = 0; i < hop; i++)
        {
            var weight = window[hop + i];
            for (var channel = 0; channel < channels; channel++)
            {
                var index = (i * channels) + channel;
                tail[index] = input[firstIndex + (hop * channels) + index] * weight;
            }
        }
    }

    /// <summary>
    /// The start in [<paramref name="low"/>, <paramref name="high"/>] whose first half best matches the
    /// natural continuation of the previous frame (the input after its first half). Ties go to the
    /// candidate nearest <paramref name="nominal"/>, so silence advances at exactly the requested rate.
    /// </summary>
    private long FindBestStart(long nominal, long low, long high)
    {
        var span = (int)(high - low) + hop;
        if (candidateMono.Length < span)
        {
            candidateMono = new float[span];
        }

        var referenceFrame = previousStart + hop;
        for (var i = 0; i < hop; i++)
        {
            reference[i] = MonoAt(referenceFrame + i);
        }

        for (var i = 0; i < span; i++)
        {
            candidateMono[i] = MonoAt(low + i);
        }

        var best = nominal;
        var bestScore = double.NegativeInfinity;
        var candidates = (int)(high - low) + 1;
        for (var k = 0; k < (2 * searchRadius) + 1; k++)
        {
            var offset = (k & 1) == 0 ? k / 2 : -((k + 1) / 2);
            var candidate = nominal + offset;
            if (candidate < low || candidate > high)
            {
                continue;
            }

            var shift = (int)(candidate - low);
            if (shift >= candidates)
            {
                continue;
            }

            double dot = 0;
            double energy = 0;
            for (var i = 0; i < hop; i++)
            {
                var sample = candidateMono[shift + i];
                dot += reference[i] * sample;
                energy += sample * sample;
            }

            var score = dot / Math.Sqrt(energy + 1e-9);
            if (score > bestScore + 1e-12)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }

    private float MonoAt(long frame)
    {
        var index = (int)(frame - inputBase) * channels;
        float sum = 0;
        for (var channel = 0; channel < channels; channel++)
        {
            sum += input[index + channel];
        }

        return sum;
    }

    // ---- Input buffer ------------------------------------------------------------------------------

    /// <summary>Drops buffered source frames before <paramref name="frame"/> (relative to the last reset).</summary>
    private void DiscardBefore(long frame)
    {
        var drop = (int)Math.Min(Math.Max(0, frame - inputBase), inputFrames);
        if (drop == 0)
        {
            return;
        }

        Array.Copy(input, drop * channels, input, 0, (inputFrames - drop) * channels);
        inputBase += drop;
        inputFrames -= drop;
    }

    /// <summary>
    /// Makes frames up to (not including) relative index <paramref name="upTo"/> available, reading
    /// from the source and zero-padding past its end.
    /// </summary>
    private void EnsureFrames(long upTo)
    {
        var needed = (int)(upTo - inputBase);
        EnsureCapacity(needed);
        while (inputFrames < needed && !sourceEnded)
        {
            var want = needed - inputFrames;
            var read = source.Read(input.AsSpan(inputFrames * channels, want * channels));
            var frames = read / channels;
            if (frames <= 0)
            {
                sourceEnded = true;
                sourceTotalFrames = inputBase + inputFrames;
                break;
            }

            inputFrames += frames;
        }

        if (inputFrames < needed)
        {
            Array.Clear(input, inputFrames * channels, (needed - inputFrames) * channels);
            inputFrames = needed;
        }
    }

    private void EnsureCapacity(int frames)
    {
        var required = frames * channels;
        if (input.Length >= required)
        {
            return;
        }

        Array.Resize(ref input, Math.Max(required, input.Length * 2));
    }
}
