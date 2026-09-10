using System.Buffers.Binary;
using NAudio.Wave;
using WhisperDesk.Audio.Recovery;

namespace WhisperDesk.Tests;

public sealed class WavHeaderRepairTests
{
    private const int SampleRate = 48_000;
    private const int Channels = 2;
    private const int BlockAlign = Channels * sizeof(float);

    [Fact]
    public void Repair_RestoresStaleSizes_AfterUnflushedAppend()
    {
        using var temporary = new TemporaryDirectory();
        var path = Path.Combine(temporary.Path, "mic.wav");
        WriteFloatWave(path, frames: 1_000);

        // Simulate a hard crash: raw frame bytes reached disk after the last header flush.
        AppendRawBytes(path, 500 * BlockAlign);

        var result = WavHeaderRepair.Repair(path, BlockAlign);

        Assert.Equal(WavHeaderRepairStatus.Repaired, result.Status);
        Assert.Equal(1_500L * BlockAlign, result.DataByteLength);
        Assert.Equal(1_500L, FrameCount(path));
    }

    [Fact]
    public void Repair_DropsPartialTrailingFrame()
    {
        using var temporary = new TemporaryDirectory();
        var path = Path.Combine(temporary.Path, "computer.wav");
        WriteFloatWave(path, frames: 1_000);
        AppendRawBytes(path, (500 * BlockAlign) + 3);

        var result = WavHeaderRepair.Repair(path, BlockAlign);

        Assert.Equal(WavHeaderRepairStatus.Repaired, result.Status);
        Assert.Equal(1_500L * BlockAlign, result.DataByteLength);
        Assert.Equal(1_500L, FrameCount(path));
    }

    [Fact]
    public void Repair_AlreadyValidFile_ReportsAlreadyValidAndIsByteIdentical()
    {
        using var temporary = new TemporaryDirectory();
        var path = Path.Combine(temporary.Path, "mic.wav");
        WriteFloatWave(path, frames: 2_400);
        var before = File.ReadAllBytes(path);

        var result = WavHeaderRepair.Repair(path, BlockAlign);

        Assert.Equal(WavHeaderRepairStatus.AlreadyValid, result.Status);
        Assert.Equal(2_400L * BlockAlign, result.DataByteLength);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void Repair_FileWithoutDataChunk_ReportsUnrecoverableWithoutThrowing()
    {
        using var temporary = new TemporaryDirectory();
        var path = Path.Combine(temporary.Path, "broken.wav");

        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write("RIFF"u8.ToArray());
            writer.Write(0u);
            writer.Write("WAVE"u8.ToArray());
            writer.Write("fmt "u8.ToArray());
            writer.Write(16u);
            writer.Write(new byte[16]);
            writer.Write("LIST"u8.ToArray());
            writer.Write(8u);
            writer.Write(new byte[8]);
        }

        var result = WavHeaderRepair.Repair(path, BlockAlign);

        Assert.Equal(WavHeaderRepairStatus.Unrecoverable, result.Status);
        Assert.False(result.HasAudio);
    }

    [Fact]
    public void Repair_FileShorterThanHeader_ReportsUnrecoverable()
    {
        using var temporary = new TemporaryDirectory();
        var path = Path.Combine(temporary.Path, "tiny.wav");
        File.WriteAllBytes(path, new byte[10]);

        var result = WavHeaderRepair.Repair(path, BlockAlign);

        Assert.Equal(WavHeaderRepairStatus.Unrecoverable, result.Status);
    }

    [Fact]
    public void Repair_ZeroedSizeFields_RecoversFrameCount()
    {
        using var temporary = new TemporaryDirectory();
        var path = Path.Combine(temporary.Path, "mic.wav");
        WriteFloatWave(path, frames: 3_000);
        ZeroSizeFields(path);

        var result = WavHeaderRepair.Repair(path, BlockAlign);

        Assert.Equal(WavHeaderRepairStatus.Repaired, result.Status);
        Assert.Equal(3_000L, FrameCount(path));
    }

    private static void WriteFloatWave(string path, int frames)
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);
        using var writer = new WaveFileWriter(path, format);
        var buffer = new float[Channels * 480];
        var written = 0;
        while (written < frames)
        {
            var take = Math.Min(480, frames - written);
            writer.WriteSamples(buffer, 0, take * Channels);
            written += take;
        }
    }

    private static void AppendRawBytes(string path, int count)
    {
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None);
        stream.Write(new byte[count]);
    }

    private static void ZeroSizeFields(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Span<byte> zero = stackalloc byte[4];

        stream.Position = 4;
        stream.Write(zero);

        // Locate the data chunk and zero its size field.
        Span<byte> chunkHeader = stackalloc byte[8];
        long position = 12;
        while (position + 8 <= stream.Length)
        {
            stream.Position = position;
            stream.ReadExactly(chunkHeader);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader[4..8]);
            if (chunkHeader[..4].SequenceEqual("data"u8))
            {
                stream.Position = position + 4;
                stream.Write(zero);
                return;
            }

            position += 8 + size + (size & 1);
        }
    }

    private static long FrameCount(string path)
    {
        using var reader = new WaveFileReader(path);
        return reader.Length / reader.WaveFormat.BlockAlign;
    }
}
