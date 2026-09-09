using NAudio.Wave;

namespace WhisperDesk.Audio.Capture;

public static class SynchronizedMixWriter
{
    public static Task CreateAsync(
        string? microphoneFile,
        string? computerFile,
        string outputFile,
        long targetFrames,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Create(microphoneFile, computerFile, outputFile, targetFrames, cancellationToken), cancellationToken);
    }

    public static void Create(
        string? microphoneFile,
        string? computerFile,
        string outputFile,
        long targetFrames,
        CancellationToken cancellationToken = default)
    {
        if (microphoneFile is null && computerFile is null)
        {
            throw new ArgumentException("At least one source file is required.");
        }

        using var microphoneReader = OpenOptional(microphoneFile);
        using var computerReader = OpenOptional(computerFile);
        var microphone = microphoneReader?.ToSampleProvider();
        var computer = computerReader?.ToSampleProvider();
        var format = RealtimeSourceWriter.WorkingFormat;
        ValidateFormat(microphone?.WaveFormat, format);
        ValidateFormat(computer?.WaveFormat, format);

        using var writer = new WaveFileWriter(outputFile, format);
        var microphoneBuffer = new float[format.SampleRate * format.Channels / 10];
        var computerBuffer = new float[microphoneBuffer.Length];
        var mixBuffer = new float[microphoneBuffer.Length];
        var framesWritten = 0L;
        var gain = microphone is not null && computer is not null ? 0.5f : 1f;

        while (framesWritten < targetFrames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var requestedFrames = (int)Math.Min(microphoneBuffer.Length / format.Channels, targetFrames - framesWritten);
            var requestedSamples = requestedFrames * format.Channels;
            Array.Clear(microphoneBuffer, 0, requestedSamples);
            Array.Clear(computerBuffer, 0, requestedSamples);

            _ = ReadUpTo(microphone, microphoneBuffer, requestedSamples);
            _ = ReadUpTo(computer, computerBuffer, requestedSamples);
            for (var index = 0; index < requestedSamples; index++)
            {
                mixBuffer[index] = Math.Clamp((microphoneBuffer[index] + computerBuffer[index]) * gain, -1f, 1f);
            }

            writer.WriteSamples(mixBuffer, 0, requestedSamples);
            framesWritten += requestedFrames;
        }
    }

    private static WaveFileReader? OpenOptional(string? path) => path is null ? null : new WaveFileReader(path);

    private static int ReadUpTo(ISampleProvider? source, float[] destination, int count)
    {
        if (source is null)
        {
            return 0;
        }

        var total = 0;
        while (total < count)
        {
            var read = source.Read(destination.AsSpan(total, count - total));
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static void ValidateFormat(WaveFormat? actual, WaveFormat expected)
    {
        if (actual is not null &&
            (actual.SampleRate != expected.SampleRate || actual.Channels != expected.Channels || actual.Encoding != WaveFormatEncoding.IeeeFloat))
        {
            throw new InvalidDataException($"Unexpected synchronized source format: {actual}.");
        }
    }
}
