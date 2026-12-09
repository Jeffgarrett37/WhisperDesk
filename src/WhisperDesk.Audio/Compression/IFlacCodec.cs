namespace WhisperDesk.Audio.Compression;

/// <summary>
/// Lossless WAV to FLAC conversion and the read-back check that must pass before an original is deleted.
/// A seam so the compression workflow can be tested without Media Foundation, and so a failing encoder can
/// be injected. Both methods are synchronous and run on a dedicated low-priority thread owned by the caller.
/// </summary>
public interface IFlacCodec
{
    /// <summary>Whether this PC can encode FLAC (probed once, never throws).</summary>
    bool IsAvailable { get; }

    /// <summary>Encodes <paramref name="wavPath"/> to <paramref name="flacPath"/> (24-bit PCM FLAC). Honors cancellation promptly.</summary>
    void Encode(string wavPath, string flacPath, CancellationToken cancellationToken);

    /// <summary>
    /// Decodes <paramref name="flacPath"/> and checks it against <paramref name="wavPath"/>: sample rate, channel
    /// count, frame count and every sample (within the 24-bit quantization step).
    /// </summary>
    /// <exception cref="InvalidDataException">The FLAC file does not reproduce the WAV.</exception>
    void Verify(string wavPath, string flacPath, CancellationToken cancellationToken);
}
