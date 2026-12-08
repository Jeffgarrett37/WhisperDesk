using System.Globalization;
using System.Runtime.InteropServices;
using NAudio.Wave;

namespace WhisperDesk.Audio.Capture;

/// <summary>
/// Pure level maths shared by the idle input meters and the recording view: peak of a raw capture
/// packet, and the decibel / fraction / label forms of a linear peak. No hardware, no state.
/// </summary>
public static class AudioLevel
{
    /// <summary>Anything quieter than this is shown as silence.</summary>
    public const double FloorDecibels = -60;

    private const char MinusSign = '−';

    /// <summary><c>20·log10(peak)</c>, floored at <see cref="FloorDecibels"/>. Zero, negative and NaN peaks are silence.</summary>
    public static double ToDecibels(float peak)
    {
        if (!(peak > 0f))
        {
            return FloorDecibels;
        }

        return Math.Max(FloorDecibels, 20.0 * Math.Log10(peak));
    }

    /// <summary>Maps a linear peak onto 0..1 along the −60..0 dB scale, for a bar or meter fill.</summary>
    public static double ToFraction(float peak) =>
        Math.Clamp((ToDecibels(peak) - FloorDecibels) / -FloorDecibels, 0.0, 1.0);

    /// <summary>
    /// The whole-dB label without a unit ("−18"), using the real minus sign so it lines up with the
    /// design; silence (at or below the floor) is "−∞".
    /// </summary>
    public static string FormatDecibels(float peak)
    {
        var decibels = ToDecibels(peak);
        if (decibels <= FloorDecibels)
        {
            return $"{MinusSign}∞";
        }

        var rounded = (int)Math.Round(decibels, MidpointRounding.AwayFromZero);
        return rounded == 0
            ? "0"
            : rounded < 0
                ? string.Create(CultureInfo.InvariantCulture, $"{MinusSign}{-rounded}")
                : string.Create(CultureInfo.InvariantCulture, $"+{rounded}");
    }

    /// <summary>WASAPI shared-mode formats are usually WAVE_FORMAT_EXTENSIBLE; read the real encoding behind it.</summary>
    private static WaveFormat Resolve(WaveFormat format) =>
        format is WaveFormatExtensible extensible ? extensible.ToStandardWaveFormat() : format;

    /// <summary>Whether <see cref="PeakOf"/> understands this capture format.</summary>
    public static bool IsSupported(WaveFormat format) => Resolve(format) is var resolved &&
        (resolved.Encoding, resolved.BitsPerSample) is
            (WaveFormatEncoding.IeeeFloat, 32) or
            (WaveFormatEncoding.Pcm, 16) or
            (WaveFormatEncoding.Pcm, 24) or
            (WaveFormatEncoding.Pcm, 32);

    /// <summary>
    /// The largest absolute sample (0..1) in one raw capture packet of <paramref name="format"/>.
    /// A trailing partial sample is ignored; an unsupported format reads as silence.
    /// </summary>
    public static float PeakOf(ReadOnlySpan<byte> data, WaveFormat format)
    {
        var peak = 0f;
        switch ((Resolve(format).Encoding, Resolve(format).BitsPerSample))
        {
            case (WaveFormatEncoding.IeeeFloat, 32):
                foreach (var sample in MemoryMarshal.Cast<byte, float>(data[..(data.Length & ~3)]))
                {
                    var magnitude = Math.Abs(sample);
                    if (magnitude > peak)
                    {
                        peak = magnitude;
                    }
                }

                break;
            case (WaveFormatEncoding.Pcm, 16):
                foreach (var sample in MemoryMarshal.Cast<byte, short>(data[..(data.Length & ~1)]))
                {
                    var magnitude = Math.Abs((int)sample) / 32768f;
                    if (magnitude > peak)
                    {
                        peak = magnitude;
                    }
                }

                break;
            case (WaveFormatEncoding.Pcm, 24):
                for (var offset = 0; offset + 3 <= data.Length; offset += 3)
                {
                    var value = (data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16)) << 8 >> 8;
                    var magnitude = Math.Abs(value) / 8388608f;
                    if (magnitude > peak)
                    {
                        peak = magnitude;
                    }
                }

                break;
            case (WaveFormatEncoding.Pcm, 32):
                foreach (var sample in MemoryMarshal.Cast<byte, int>(data[..(data.Length & ~3)]))
                {
                    var magnitude = Math.Abs((long)sample) / 2147483648f;
                    if (magnitude > peak)
                    {
                        peak = magnitude;
                    }
                }

                break;
            default:
                return 0f;
        }

        // NaN compares false above, so it never becomes the peak.
        return Math.Min(peak, 1f);
    }
}
