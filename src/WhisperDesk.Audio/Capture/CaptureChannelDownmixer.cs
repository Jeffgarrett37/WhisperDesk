using System.Buffers.Binary;
using System.Numerics;
using NAudio.Wave;

namespace WhisperDesk.Audio.Capture;

/// <summary>
/// Folds a capture source that exposes more than two channels down to the stereo working
/// format before it reaches the mixer. Four-channel laptop microphone arrays and surround
/// output devices captured through loopback both report such formats, and NAudio.Extras'
/// <c>CaptureMixerInput</c> only adapts a matching channel count or mono-to-stereo — anything
/// wider throws "No channel conversion from N to 2 channels" while the recording is starting.
/// </summary>
/// <remarks>
/// Output is always 32-bit IEEE float stereo at the source sample rate, so the mixer is left
/// with nothing but its usual resampling to do. Instances are not thread safe: each capture
/// source owns one and feeds it from its own capture callback.
/// </remarks>
public sealed class CaptureChannelDownmixer
{
    private const int OutputChannels = 2;
    private const int OutputFrameSize = OutputChannels * sizeof(float);

    // -3 dB, the conventional fold-down coefficient for a channel shared between or moved
    // onto the front pair.
    private const float Attenuated = 0.70710678f;
    private const float Halved = 0.5f;
    private const float Quartered = 0.35355339f;

    private readonly SourceSampleFormat sampleFormat;
    private readonly int sourceChannels;
    private readonly int sourceFrameSize;
    private readonly float[] weights;
    private readonly byte[] carry;
    private byte[] output = [];
    private int carryLength;

    /// <summary>
    /// Creates a downmixer for <paramref name="sourceFormat"/>.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// The source carries samples this project cannot decode (anything other than 32-bit IEEE
    /// float or 16/24/32-bit integer PCM).
    /// </exception>
    public CaptureChannelDownmixer(WaveFormat sourceFormat)
    {
        ArgumentNullException.ThrowIfNull(sourceFormat);
        var channelMask = sourceFormat is WaveFormatExtensible extensible ? extensible.ChannelMask : 0;
        var resolved = sourceFormat is WaveFormatExtensible resolvable ? resolvable.ToStandardWaveFormat() : sourceFormat;
        sampleFormat = ResolveSampleFormat(resolved);
        sourceChannels = sourceFormat.Channels;
        sourceFrameSize = sourceChannels * BytesPerSample(sampleFormat);
        weights = BuildStereoWeights(sourceChannels, channelMask);
        carry = new byte[sourceFrameSize];
        OutputFormat = WaveFormat.CreateIeeeFloatWaveFormat(sourceFormat.SampleRate, OutputChannels);
    }

    private enum SourceSampleFormat
    {
        Float32,
        Pcm16,
        Pcm24,
        Pcm32,
    }

    /// <summary>The stereo IEEE float format this downmixer emits.</summary>
    public WaveFormat OutputFormat { get; }

    /// <summary>
    /// Whether <paramref name="sourceFormat"/> has to be folded down before the mixer can take
    /// it. Mono and stereo sources are left alone: the mixer already adapts those itself.
    /// </summary>
    public static bool IsRequired(WaveFormat sourceFormat)
    {
        ArgumentNullException.ThrowIfNull(sourceFormat);
        return sourceFormat.Channels > OutputChannels;
    }

    /// <summary>
    /// Folds one captured packet down to stereo IEEE float. The returned span points at an
    /// internal buffer that the next call overwrites, so hand it straight to the mixer input.
    /// A packet that does not end on a frame boundary carries its remainder over to the next
    /// call rather than skewing every channel after it.
    /// </summary>
    public ReadOnlySpan<byte> Convert(ReadOnlySpan<byte> source)
    {
        var frames = (carryLength + source.Length) / sourceFrameSize;
        if (frames == 0)
        {
            source.CopyTo(carry.AsSpan(carryLength));
            carryLength += source.Length;
            return ReadOnlySpan<byte>.Empty;
        }

        var required = frames * OutputFrameSize;
        if (output.Length < required)
        {
            output = new byte[required];
        }

        var written = 0;
        var position = 0;
        if (carryLength > 0)
        {
            var needed = sourceFrameSize - carryLength;
            source[..needed].CopyTo(carry.AsSpan(carryLength));
            carryLength = 0;
            position = needed;
            WriteFrame(carry, output.AsSpan(written, OutputFrameSize));
            written += OutputFrameSize;
        }

        while (source.Length - position >= sourceFrameSize)
        {
            WriteFrame(source.Slice(position, sourceFrameSize), output.AsSpan(written, OutputFrameSize));
            position += sourceFrameSize;
            written += OutputFrameSize;
        }

        var leftover = source.Length - position;
        if (leftover > 0)
        {
            source[position..].CopyTo(carry);
            carryLength = leftover;
        }

        return output.AsSpan(0, written);
    }

    /// <summary>
    /// Builds the per-channel stereo contribution for a source of <paramref name="channels"/>
    /// channels laid out according to <paramref name="channelMask"/>.
    /// </summary>
    /// <remarks>
    /// A usable WAVE channel mask gives a real speaker layout, so each position folds onto the
    /// front pair at the conventional coefficients and the LFE is dropped rather than turned
    /// into rumble on both sides. Weights deliberately are not normalised there: stereo content
    /// playing through a surround endpoint leaves the back channels silent, and normalising
    /// would make that recording several dB quieter than the same material on a stereo endpoint.
    /// Without a usable mask the channels are unlabelled — a microphone array's raw capsules,
    /// typically all carrying the same voice — so they are averaged instead, which keeps unity
    /// gain where summing four correlated capsules would clip.
    /// </remarks>
    private static float[] BuildStereoWeights(int channels, int channelMask)
    {
        var weights = new float[channels * OutputChannels];
        if (TryBuildLayoutWeights(channels, channelMask, weights))
        {
            return weights;
        }

        var share = 1f / channels;
        Array.Fill(weights, share);
        return weights;
    }

    private static bool TryBuildLayoutWeights(int channels, int channelMask, float[] weights)
    {
        const int knownPositions = 18;
        if (channelMask == 0 || BitOperations.PopCount((uint)channelMask) != channels)
        {
            return false;
        }

        if ((channelMask >> knownPositions) != 0)
        {
            return false;
        }

        var front = (int)(Speakers.FrontLeft | Speakers.FrontRight);
        if ((channelMask & front) != front)
        {
            // Without a front pair there is no stereo image to preserve; average instead.
            return false;
        }

        var channel = 0;
        for (var position = 0; position < knownPositions; position++)
        {
            var speaker = (Speakers)(1 << position);
            if ((channelMask & (int)speaker) == 0)
            {
                continue;
            }

            var (left, right) = PositionWeights(speaker);
            weights[channel * OutputChannels] = left;
            weights[(channel * OutputChannels) + 1] = right;
            channel++;
        }

        return true;
    }

    private static (float Left, float Right) PositionWeights(Speakers speaker) => speaker switch
    {
        Speakers.FrontLeft => (1f, 0f),
        Speakers.FrontRight => (0f, 1f),
        Speakers.FrontCenter => (Attenuated, Attenuated),
        // The LFE is dropped: folding it into both sides only adds rumble to a stereo track.
        Speakers.LowFrequency => (0f, 0f),
        Speakers.BackLeft => (Attenuated, 0f),
        Speakers.BackRight => (0f, Attenuated),
        Speakers.FrontLeftOfCenter => (Attenuated, 0f),
        Speakers.FrontRightOfCenter => (0f, Attenuated),
        Speakers.BackCenter => (Halved, Halved),
        Speakers.SideLeft => (Attenuated, 0f),
        Speakers.SideRight => (0f, Attenuated),
        Speakers.TopCenter => (Halved, Halved),
        Speakers.TopFrontLeft => (Halved, 0f),
        Speakers.TopFrontCenter => (Quartered, Quartered),
        Speakers.TopFrontRight => (0f, Halved),
        Speakers.TopBackLeft => (Halved, 0f),
        Speakers.TopBackCenter => (Quartered, Quartered),
        Speakers.TopBackRight => (0f, Halved),
        _ => (0f, 0f),
    };

    private static SourceSampleFormat ResolveSampleFormat(WaveFormat format) =>
        (format.Encoding, format.BitsPerSample) switch
        {
            (WaveFormatEncoding.IeeeFloat, 32) => SourceSampleFormat.Float32,
            (WaveFormatEncoding.Pcm, 16) => SourceSampleFormat.Pcm16,
            (WaveFormatEncoding.Pcm, 24) => SourceSampleFormat.Pcm24,
            (WaveFormatEncoding.Pcm, 32) => SourceSampleFormat.Pcm32,
            _ => throw new NotSupportedException(
                $"A {format.Channels}-channel {format.Encoding} {format.BitsPerSample}-bit capture format cannot be folded down to stereo."),
        };

    private static int BytesPerSample(SourceSampleFormat format) => format switch
    {
        SourceSampleFormat.Float32 => 4,
        SourceSampleFormat.Pcm16 => 2,
        SourceSampleFormat.Pcm24 => 3,
        _ => 4,
    };

    private void WriteFrame(ReadOnlySpan<byte> frame, Span<byte> destination)
    {
        var left = 0f;
        var right = 0f;
        for (var channel = 0; channel < sourceChannels; channel++)
        {
            var sample = ReadSample(frame, channel);
            left += sample * weights[channel * OutputChannels];
            right += sample * weights[(channel * OutputChannels) + 1];
        }

        BinaryPrimitives.WriteSingleLittleEndian(destination, Math.Clamp(left, -1f, 1f));
        BinaryPrimitives.WriteSingleLittleEndian(destination[sizeof(float)..], Math.Clamp(right, -1f, 1f));
    }

    private float ReadSample(ReadOnlySpan<byte> frame, int channel)
    {
        switch (sampleFormat)
        {
            case SourceSampleFormat.Float32:
                var value = BinaryPrimitives.ReadSingleLittleEndian(frame[(channel * sizeof(float))..]);
                return float.IsFinite(value) ? value : 0f;
            case SourceSampleFormat.Pcm16:
                return BinaryPrimitives.ReadInt16LittleEndian(frame[(channel * sizeof(short))..]) / 32_768f;
            case SourceSampleFormat.Pcm24:
                var offset = channel * 3;
                var packed = frame[offset] | (frame[offset + 1] << 8) | ((sbyte)frame[offset + 2] << 16);
                return packed / 8_388_608f;
            default:
                return BinaryPrimitives.ReadInt32LittleEndian(frame[(channel * sizeof(int))..]) / 2_147_483_648f;
        }
    }
}
