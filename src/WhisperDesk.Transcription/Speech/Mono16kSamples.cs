using NAudio.Wave;

namespace WhisperDesk.Transcription.Speech;

/// <summary>
/// Reads an entire 16 kHz mono PCM WAV file into one float array. Shared by
/// <see cref="Speakers.SherpaSpeakerDiarizer"/> and <see cref="SileroSpeechDetector"/>, the two
/// callers that need the whole preprocessed track in memory at once. Bounded but linear: roughly
/// 230 MB per hour of audio (16,000 samples/s x 4 bytes/float x 3,600 s), documented in
/// docs/transcription.md.
/// </summary>
internal static class Mono16kSamples
{
    public static float[] Read(string path)
    {
        using var reader = new WaveFileReader(path);
        if (reader.WaveFormat.SampleRate != 16_000 || reader.WaveFormat.Channels != 1)
        {
            throw new InvalidOperationException(
                $"Expected 16 kHz mono audio; got {reader.WaveFormat.SampleRate} Hz, {reader.WaveFormat.Channels} channel(s).");
        }

        var sampleProvider = reader.ToSampleProvider();
        var bytesPerSample = reader.WaveFormat.BitsPerSample / 8;
        var totalSamples = checked((int)(reader.Length / bytesPerSample));
        var samples = new float[totalSamples];
        var offset = 0;
        int read;
        while (offset < samples.Length && (read = sampleProvider.Read(samples.AsSpan(offset))) > 0)
        {
            offset += read;
        }

        return offset == samples.Length ? samples : samples[..offset];
    }
}
