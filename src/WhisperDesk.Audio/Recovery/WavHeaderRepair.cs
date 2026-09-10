using System.Buffers.Binary;

namespace WhisperDesk.Audio.Recovery;

public enum WavHeaderRepairStatus
{
    /// <summary>The RIFF/data size fields were stale and have been rewritten to match the file on disk.</summary>
    Repaired,

    /// <summary>The size fields already matched the file; nothing was written.</summary>
    AlreadyValid,

    /// <summary>No <c>data</c> chunk was found, or the file is shorter than its own header.</summary>
    Unrecoverable,
}

public readonly record struct WavHeaderRepairResult(WavHeaderRepairStatus Status, long DataByteLength)
{
    public bool HasAudio => Status is not WavHeaderRepairStatus.Unrecoverable && DataByteLength > 0;
}

/// <summary>
/// Pure byte-level RIFF header fixup for a WAV file whose <c>data</c>/RIFF size fields were left stale by
/// a hard process termination. NAudio's <c>WaveFileWriter</c> flushes header sizes every few seconds during
/// capture, so a crashed file is usually only stale by the last unflushed window — but it may also never
/// have been flushed at all. Never throws for a malformed file; reports <see cref="WavHeaderRepairStatus.Unrecoverable"/>.
/// </summary>
public static class WavHeaderRepair
{
    public static WavHeaderRepairResult Repair(string path, int blockAlign)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(blockAlign);

        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var fileLength = stream.Length;

        // Smallest conceivable header: RIFF(12) + minimal fmt (8 + 16) + data header (8) = 44.
        if (fileLength < 44)
        {
            return new WavHeaderRepairResult(WavHeaderRepairStatus.Unrecoverable, 0);
        }

        Span<byte> header = stackalloc byte[12];
        stream.ReadExactly(header);
        if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..12].SequenceEqual("WAVE"u8))
        {
            return new WavHeaderRepairResult(WavHeaderRepairStatus.Unrecoverable, 0);
        }

        var declaredRiffSize = BinaryPrimitives.ReadUInt32LittleEndian(header[4..8]);

        // Walk the chunk list from offset 12: id[4] + uint32 size + payload (payload padded to even).
        // Do not assume a fixed data offset: WaveFileWriter emits an extended fmt chunk plus a fact chunk
        // for IEEE-float, so the data chunk does not start at byte 44.
        long position = 12;
        long dataPayloadOffset = -1;
        long declaredDataSize = -1;
        Span<byte> chunkHeader = stackalloc byte[8];
        while (position + 8 <= fileLength)
        {
            stream.Position = position;
            stream.ReadExactly(chunkHeader);
            var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader[4..8]);
            if (chunkHeader[..4].SequenceEqual("data"u8))
            {
                dataPayloadOffset = position + 8;
                declaredDataSize = chunkSize;
                break;
            }

            // Advance past this chunk's payload, padded to an even boundary.
            position += 8 + chunkSize + (chunkSize & 1);
        }

        if (dataPayloadOffset < 0 || dataPayloadOffset > fileLength)
        {
            return new WavHeaderRepairResult(WavHeaderRepairStatus.Unrecoverable, 0);
        }

        var availableBytes = fileLength - dataPayloadOffset;
        var correctedDataSize = availableBytes - (availableBytes % blockAlign);

        // The RIFF/data size fields are unsigned 32-bit. A recording that ran long enough to exceed
        // 4 GiB cannot express its real length here, so cap to the largest block-aligned size that
        // fits: downstream readers then see a valid (if truncated) file rather than a wrapped size.
        var maxDataSize = uint.MaxValue - (dataPayloadOffset - 8);
        if (correctedDataSize > maxDataSize)
        {
            correctedDataSize = maxDataSize - (maxDataSize % blockAlign);
        }

        var correctedRiffSize = dataPayloadOffset + correctedDataSize - 8;

        if (declaredDataSize == correctedDataSize && declaredRiffSize == correctedRiffSize)
        {
            return new WavHeaderRepairResult(WavHeaderRepairStatus.AlreadyValid, correctedDataSize);
        }

        Span<byte> value = stackalloc byte[4];

        BinaryPrimitives.WriteUInt32LittleEndian(value, (uint)correctedRiffSize);
        stream.Position = 4;
        stream.Write(value);

        BinaryPrimitives.WriteUInt32LittleEndian(value, (uint)correctedDataSize);
        stream.Position = dataPayloadOffset - 4;
        stream.Write(value);

        stream.Flush();
        return new WavHeaderRepairResult(WavHeaderRepairStatus.Repaired, correctedDataSize);
    }
}
