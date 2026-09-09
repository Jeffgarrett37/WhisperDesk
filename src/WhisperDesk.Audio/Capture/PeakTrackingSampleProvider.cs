using NAudio.Wave;

namespace WhisperDesk.Audio.Capture;

internal sealed class PeakTrackingSampleProvider(ISampleProvider source) : ISampleProvider
{
    private float peak;

    public WaveFormat WaveFormat => source.WaveFormat;

    public float Peak => Volatile.Read(ref peak);

    public int Read(Span<float> buffer)
    {
        var read = source.Read(buffer);
        var currentPeak = 0f;
        for (var index = 0; index < read; index++)
        {
            currentPeak = Math.Max(currentPeak, Math.Abs(buffer[index]));
        }

        Volatile.Write(ref peak, Math.Clamp(currentPeak, 0f, 1f));
        return read;
    }
}
