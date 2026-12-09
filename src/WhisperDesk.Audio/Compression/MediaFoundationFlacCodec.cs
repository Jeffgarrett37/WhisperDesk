using Microsoft.Extensions.Logging;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace WhisperDesk.Audio.Compression;

/// <summary>
/// FLAC through the Windows Media Foundation encoder and decoder (no extra package). FLAC holds integer PCM,
/// so the float WAV is converted to 24-bit PCM on the fly, clamped to [-1, 1] and rounded to the nearest step.
/// </summary>
public sealed class MediaFoundationFlacCodec(ILogger<MediaFoundationFlacCodec> logger) : IFlacCodec
{
    // MFAudioFormat_FLAC.
    private static readonly Guid FlacSubtype = new("0000F1AC-0000-0010-8000-00AA00389B71");

    // 24-bit signed PCM spans -2^23 .. 2^23-1; decoding divides by 2^23.
    private const double Scale = 8_388_608d;

    // Rounding to a 24-bit step is off by at most half a step (2^-24); one whole step is allowed so a
    // decoder that truncates instead of rounding is still accepted, and nothing larger is.
    private const float Tolerance = 1f / 8_388_608f;

    private const int BlockFrames = 8192;

    private readonly Lazy<bool> available = new(() => Probe(logger));

    public bool IsAvailable => available.Value;

    public void Encode(string wavPath, string flacPath, CancellationToken cancellationToken)
    {
        using var reader = new WaveFileReader(wavPath);
        var source = reader.ToSampleProvider();
        var sampleRate = source.WaveFormat.SampleRate;
        var channels = source.WaveFormat.Channels;
        var outputType = MediaFoundationEncoder.GetOutputMediaTypes(FlacSubtype)
            .FirstOrDefault(type => type.SampleRate == sampleRate && type.ChannelCount == channels && type.BitsPerSample == 24)
            ?? throw new NotSupportedException($"The FLAC encoder does not support {sampleRate} Hz with {channels} channel(s).");

        var pcm24 = new Pcm24WaveProvider(source, cancellationToken);
        using var encoder = new MediaFoundationEncoder(outputType);
        encoder.Encode(flacPath, pcm24);
    }

    public void Verify(string wavPath, string flacPath, CancellationToken cancellationToken)
    {
        using var wav = new WaveFileReader(wavPath);
        using var flac = new MediaFoundationReader(flacPath);
        var expected = wav.ToSampleProvider();
        var decoded = flac.ToSampleProvider();
        var channels = expected.WaveFormat.Channels;
        if (decoded.WaveFormat.SampleRate != expected.WaveFormat.SampleRate || decoded.WaveFormat.Channels != channels)
        {
            throw new InvalidDataException(
                $"The FLAC file is {decoded.WaveFormat.SampleRate} Hz / {decoded.WaveFormat.Channels} ch but the WAV is {expected.WaveFormat.SampleRate} Hz / {channels} ch.");
        }

        var expectedBuffer = new float[BlockFrames * channels];
        var decodedBuffer = new float[BlockFrames * channels];
        long frames = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var expectedFrames = ReadFully(expected, expectedBuffer) / channels;
            var decodedFrames = ReadFully(decoded, decodedBuffer) / channels;
            if (expectedFrames != decodedFrames)
            {
                throw new InvalidDataException(
                    $"The FLAC file has a different frame count than the WAV (around frame {frames + Math.Min(expectedFrames, decodedFrames)}).");
            }

            if (expectedFrames == 0)
            {
                return;
            }

            var samples = expectedFrames * channels;
            for (var i = 0; i < samples; i++)
            {
                var want = Math.Clamp(expectedBuffer[i], -1f, 1f);
                if (MathF.Abs(want - decodedBuffer[i]) > Tolerance)
                {
                    throw new InvalidDataException($"The FLAC file differs from the WAV near frame {frames + (i / channels)}.");
                }
            }

            frames += expectedFrames;
        }
    }

    private static int ReadFully(ISampleProvider provider, float[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = provider.Read(buffer.AsSpan(total));
            if (read <= 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static bool Probe(ILogger logger)
    {
        try
        {
            MediaFoundationApi.Startup();
            return MediaFoundationEncoder.GetOutputMediaTypes(FlacSubtype).Length > 0;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Media Foundation FLAC encoder probe failed");
            return false;
        }
    }

    /// <summary>Float samples to little-endian 24-bit PCM, whole frames only, checking for cancellation on every read.</summary>
    private sealed class Pcm24WaveProvider(ISampleProvider source, CancellationToken cancellationToken) : IWaveProvider
    {
        private readonly int channels = source.WaveFormat.Channels;
        private readonly float[] floats = new float[BlockFrames * source.WaveFormat.Channels];

        public WaveFormat WaveFormat { get; } = new(source.WaveFormat.SampleRate, 24, source.WaveFormat.Channels);

        public int Read(Span<byte> buffer)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var wanted = Math.Min(buffer.Length / 3, floats.Length);
            wanted -= wanted % channels;
            if (wanted <= 0)
            {
                return 0;
            }

            var read = source.Read(floats.AsSpan(0, wanted));
            read -= read % channels;
            for (var i = 0; i < read; i++)
            {
                var sample = float.IsNaN(floats[i]) ? 0f : Math.Clamp(floats[i], -1f, 1f);
                var scaled = Math.Round(sample * Scale, MidpointRounding.ToEven);
                var value = (int)Math.Clamp(scaled, -8_388_608d, 8_388_607d);
                var at = i * 3;
                buffer[at] = (byte)value;
                buffer[at + 1] = (byte)(value >> 8);
                buffer[at + 2] = (byte)(value >> 16);
            }

            return read * 3;
        }
    }
}
