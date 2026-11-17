using System.Buffers.Binary;
using NAudio.Extras;
using NAudio.Wave;
using WhisperDesk.Audio.Capture;

namespace WhisperDesk.Tests;

public sealed class CaptureChannelDownmixerTests
{
    private const float Attenuated = 0.70710678f;

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(8, true)]
    public void IsRequired_OnlyForSourcesWiderThanStereo(int channels, bool expected)
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(48_000, channels);

        Assert.Equal(expected, CaptureChannelDownmixer.IsRequired(format));
    }

    [Fact]
    public void OutputFormat_IsStereoFloatAtTheSourceSampleRate()
    {
        var downmixer = new CaptureChannelDownmixer(WaveFormat.CreateIeeeFloatWaveFormat(44_100, 4));

        Assert.Equal(44_100, downmixer.OutputFormat.SampleRate);
        Assert.Equal(2, downmixer.OutputFormat.Channels);
        Assert.Equal(WaveFormatEncoding.IeeeFloat, downmixer.OutputFormat.Encoding);
        Assert.Equal(32, downmixer.OutputFormat.BitsPerSample);
    }

    [Fact]
    public void Convert_QuadLayout_FoldsBackChannelsOntoTheirOwnSide()
    {
        // Four-channel float capture laid out as front L/R plus back L/R.
        var downmixer = new CaptureChannelDownmixer(Extensible(channels: 4, Speakers.Quad));

        var result = ReadFloats(downmixer.Convert(FloatFrames(0.4f, 0.2f, 0.2f, 0.1f)));

        Assert.Equal(2, result.Length);
        Assert.Equal(0.4f + (Attenuated * 0.2f), result[0], 5);
        Assert.Equal(0.2f + (Attenuated * 0.1f), result[1], 5);
    }

    [Fact]
    public void Convert_FiveOneLayout_SplitsCentreAndDropsTheLowFrequencyChannel()
    {
        var downmixer = new CaptureChannelDownmixer(Extensible(channels: 6, Speakers.Surround51));

        // Stream order follows the mask's ascending speaker bits: FL, FR, FC, LFE, SL, SR.
        var result = ReadFloats(downmixer.Convert(FloatFrames(0.1f, 0.2f, 0.3f, 0.9f, 0.4f, 0.5f)));

        Assert.Equal(0.1f + (Attenuated * 0.3f) + (Attenuated * 0.4f), result[0], 5);
        Assert.Equal(0.2f + (Attenuated * 0.3f) + (Attenuated * 0.5f), result[1], 5);
    }

    [Fact]
    public void Convert_WithoutAChannelMask_AveragesEveryChannelIntoBothSides()
    {
        // A microphone array reports raw capsules with no speaker layout; averaging keeps unity
        // gain where summing four correlated capsules would clip.
        var downmixer = new CaptureChannelDownmixer(WaveFormat.CreateIeeeFloatWaveFormat(48_000, 4));

        var result = ReadFloats(downmixer.Convert(FloatFrames(0.2f, 0.4f, 0.6f, 0.8f)));

        Assert.Equal(0.5f, result[0], 5);
        Assert.Equal(0.5f, result[1], 5);
    }

    [Fact]
    public void Convert_MaskThatDoesNotMatchTheChannelCount_FallsBackToAveraging()
    {
        var downmixer = new CaptureChannelDownmixer(Extensible(channels: 4, Speakers.Stereo));

        var result = ReadFloats(downmixer.Convert(FloatFrames(0.2f, 0.4f, 0.6f, 0.8f)));

        Assert.Equal(0.5f, result[0], 5);
        Assert.Equal(0.5f, result[1], 5);
    }

    [Fact]
    public void Convert_SixteenBitPcmSource_ScalesSamplesToFloat()
    {
        var downmixer = new CaptureChannelDownmixer(new WaveFormat(48_000, 16, 4));
        var frame = new byte[8];
        BinaryPrimitives.WriteInt16LittleEndian(frame, 16_384);

        var result = ReadFloats(downmixer.Convert(frame));

        Assert.Equal(0.125f, result[0], 5);
        Assert.Equal(0.125f, result[1], 5);
    }

    [Fact]
    public void Convert_TwentyFourBitPcmSource_SignExtendsNegativeSamples()
    {
        var downmixer = new CaptureChannelDownmixer(new WaveFormat(48_000, 24, 4));
        var frame = new byte[12];
        // -4194304 == -0.5 in 24-bit PCM.
        frame[0] = 0x00;
        frame[1] = 0x00;
        frame[2] = 0xC0;

        var result = ReadFloats(downmixer.Convert(frame));

        Assert.Equal(-0.125f, result[0], 5);
        Assert.Equal(-0.125f, result[1], 5);
    }

    [Fact]
    public void Convert_ManyFrames_ProducesOneStereoFrameEach()
    {
        var downmixer = new CaptureChannelDownmixer(WaveFormat.CreateIeeeFloatWaveFormat(48_000, 4));
        var samples = new float[400];
        for (var index = 0; index < samples.Length; index++)
        {
            samples[index] = 0.25f;
        }

        var result = ReadFloats(downmixer.Convert(FloatFrames(samples)));

        Assert.Equal(200, result.Length);
        Assert.All(result, sample => Assert.Equal(0.25f, sample, 5));
    }

    [Fact]
    public void Convert_PacketSplitMidFrame_CarriesTheRemainderIntoTheNextPacket()
    {
        var downmixer = new CaptureChannelDownmixer(WaveFormat.CreateIeeeFloatWaveFormat(48_000, 4));
        var twoFrames = FloatFrames(0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f);

        var first = ReadFloats(downmixer.Convert(twoFrames.AsSpan(0, 24)));
        var second = ReadFloats(downmixer.Convert(twoFrames.AsSpan(24)));

        Assert.Equal(2, first.Length);
        Assert.Equal(0.25f, first[0], 5);
        Assert.Equal(2, second.Length);
        Assert.Equal(0.65f, second[0], 5);
    }

    [Fact]
    public void Convert_PacketSmallerThanOneFrame_EmitsNothingYet()
    {
        var downmixer = new CaptureChannelDownmixer(WaveFormat.CreateIeeeFloatWaveFormat(48_000, 4));

        Assert.True(downmixer.Convert(new byte[4]).IsEmpty);
    }

    [Fact]
    public void Convert_SurroundFoldDownAboveUnity_IsClamped()
    {
        var downmixer = new CaptureChannelDownmixer(Extensible(channels: 4, Speakers.Quad));

        var result = ReadFloats(downmixer.Convert(FloatFrames(1f, -1f, 1f, -1f)));

        Assert.Equal(1f, result[0], 5);
        Assert.Equal(-1f, result[1], 5);
    }

    [Fact]
    public void Convert_NonFiniteSample_IsTreatedAsSilence()
    {
        var downmixer = new CaptureChannelDownmixer(WaveFormat.CreateIeeeFloatWaveFormat(48_000, 4));

        var result = ReadFloats(downmixer.Convert(FloatFrames(float.NaN, 0.4f, 0.4f, 0.4f)));

        Assert.Equal(0.3f, result[0], 5);
    }

    [Fact]
    public void Constructor_UndecodableSampleContainer_ThrowsNotSupportedException()
    {
        var format = new WaveFormat(48_000, 8, 4);

        var exception = Assert.Throws<NotSupportedException>(() => new CaptureChannelDownmixer(format));
        Assert.Contains("stereo", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CaptureMixerInput_RejectsAFourChannelSourceButAcceptsItsFoldDown()
    {
        var sourceFormat = Extensible(channels: 4, Speakers.Quad);
        var targetFormat = WaveFormat.CreateIeeeFloatWaveFormat(48_000, 2);

        // The mixer input is what used to fail the moment recording started on a four-channel
        // microphone array: "No channel conversion from 4 to 2 channels".
        Assert.Throws<NotSupportedException>(() => new CaptureMixerInput(sourceFormat, targetFormat, TimeSpan.FromSeconds(2)));

        var downmixer = new CaptureChannelDownmixer(sourceFormat);
        var input = new CaptureMixerInput(downmixer.OutputFormat, targetFormat, TimeSpan.FromSeconds(2));
        input.AddSamples(downmixer.Convert(FloatFrames(0.4f, 0.2f, 0f, 0f)));
        var mixed = new float[2];

        var read = input.SampleProvider.Read(mixed);

        Assert.Equal(2, read);
        Assert.Equal(0.4f, mixed[0], 5);
        Assert.Equal(0.2f, mixed[1], 5);
    }

    private static WaveFormatExtensible Extensible(int channels, Speakers channelMask) =>
        new(48_000, 32, channels, true, 32, channelMask);

    private static byte[] FloatFrames(params float[] samples)
    {
        var bytes = new byte[samples.Length * sizeof(float)];
        for (var index = 0; index < samples.Length; index++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(index * sizeof(float)), samples[index]);
        }

        return bytes;
    }

    private static float[] ReadFloats(ReadOnlySpan<byte> bytes)
    {
        var values = new float[bytes.Length / sizeof(float)];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = BinaryPrimitives.ReadSingleLittleEndian(bytes[(index * sizeof(float))..]);
        }

        return values;
    }
}
