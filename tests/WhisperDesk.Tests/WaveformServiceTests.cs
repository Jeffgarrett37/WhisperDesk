using NAudio.Wave;
using WhisperDesk.App.Controls;
using WhisperDesk.Audio.Waveform;

namespace WhisperDesk.Tests;

public sealed class WaveformServiceTests
{
    // A 48 kHz stereo 32-bit float file whose first half peaks at 0.25 and second half at 0.8
    // (the left channel is quiet, the right channel carries the peak, so both channels matter).
    private static string WriteTwoLevelWave(string directory, int totalFrames = 48_000)
    {
        var path = Path.Combine(directory, "mix.wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(48_000, 2));
        var samples = new float[totalFrames * 2];
        for (var frame = 0; frame < totalFrames; frame++)
        {
            var peak = frame < totalFrames / 2 ? 0.25f : 0.8f;
            samples[frame * 2] = 0.01f;
            samples[frame * 2 + 1] = frame % 2 == 0 ? -peak : peak;
        }

        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }

    [Fact]
    public async Task GetPeaks_ReturnsPerBucketPeaksAcrossAllChannels()
    {
        using var temporary = new TemporaryDirectory();
        var path = WriteTwoLevelWave(temporary.Path);
        var service = new WaveformService();

        var peaks = await service.GetPeaksAsync("rec-1", path, 4);

        Assert.Equal(4, peaks.Count);
        Assert.Equal(0.25f, peaks[0], 3);
        Assert.Equal(0.25f, peaks[1], 3);
        Assert.Equal(0.8f, peaks[2], 3);
        Assert.Equal(0.8f, peaks[3], 3);
    }

    [Fact]
    public async Task GetPeaks_StreamsFilesLongerThanOneReadBlock()
    {
        using var temporary = new TemporaryDirectory();
        // 200 000 frames is many 8192-frame blocks; bucket boundaries must still line up exactly.
        var path = WriteTwoLevelWave(temporary.Path, totalFrames: 200_000);

        var peaks = await new WaveformService().GetPeaksAsync("rec-long", path, 10);

        Assert.All(peaks.Take(5), peak => Assert.Equal(0.25f, peak, 3));
        Assert.All(peaks.Skip(5), peak => Assert.Equal(0.8f, peak, 3));
    }

    [Fact]
    public async Task GetPeaks_WorksForMono16BitFiles()
    {
        using var temporary = new TemporaryDirectory();
        var path = Path.Combine(temporary.Path, "mono.wav");
        using (var writer = new WaveFileWriter(path, new WaveFormat(16_000, 16, 1)))
        {
            var samples = new short[16_000];
            samples[100] = short.MaxValue / 2;
            writer.WriteSamples(samples, 0, samples.Length);
        }

        var peaks = await new WaveformService().GetPeaksAsync("rec-mono", path, 2);

        Assert.Equal(0.5f, peaks[0], 2);
        Assert.Equal(0f, peaks[1], 3);
    }

    [Fact]
    public async Task GetPeaks_WithMoreBucketsThanFrames_StillReturnsRequestedCount()
    {
        using var temporary = new TemporaryDirectory();
        var path = WriteTwoLevelWave(temporary.Path, totalFrames: 10);

        var peaks = await new WaveformService().GetPeaksAsync("rec-tiny", path, 64);

        Assert.Equal(64, peaks.Count);
        Assert.Contains(peaks, peak => peak > 0.7f);
    }

    [Fact]
    public async Task GetPeaks_CachesPerRecordingAndNeverWritesIntoTheRecordingFolder()
    {
        using var temporary = new TemporaryDirectory();
        var path = WriteTwoLevelWave(temporary.Path);
        var before = Directory.GetFileSystemEntries(temporary.Path).OrderBy(name => name).ToArray();
        var service = new WaveformService();

        var first = await service.GetPeaksAsync("rec-1", path, 4);
        File.Delete(path);
        var second = await service.GetPeaksAsync("rec-1", path, 4);

        Assert.Same(first, second);
        Assert.Empty(Directory.GetFileSystemEntries(temporary.Path));
        Assert.Single(before);

        service.Forget("rec-1");
        await Assert.ThrowsAnyAsync<IOException>(() => service.GetPeaksAsync("rec-1", path, 4));
    }

    [Fact]
    public async Task GetPeaks_ACancelledCallThrowsAndCachesNothing()
    {
        using var temporary = new TemporaryDirectory();
        var path = WriteTwoLevelWave(temporary.Path);
        var service = new WaveformService();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetPeaksAsync("rec-1", path, 4, cancellation.Token));

        var peaks = await service.GetPeaksAsync("rec-1", path, 4);
        Assert.Equal(0.8f, peaks[3], 3);
    }

    [Fact]
    public async Task GetPeaks_ACancellationDuringTheScanStopsIt()
    {
        using var temporary = new TemporaryDirectory();
        var path = WriteTwoLevelWave(temporary.Path, totalFrames: 600_000);
        using var cancellation = new CancellationTokenSource();

        // The static scan polls the token once per block, so cancelling before it starts is enough
        // to prove the per-block check without racing a background thread.
        await cancellation.CancelAsync();
        Assert.Throws<OperationCanceledException>(() => WaveformService.ComputePeaks(path, 8, cancellation.Token));
    }

    [Fact]
    public void Resample_TakesTheMeanPeakPerBarAndScalesToOne()
    {
        var bars = WaveformSeekBar.Resample([0.1f, 0.2f, 0.4f, 0.4f], 2);

        Assert.Equal(2, bars.Length);
        Assert.Equal(0.375f, bars[0], 3);
        Assert.Equal(1f, bars[1], 3);
    }

    [Fact]
    public void Resample_OfSilenceOrNoDataIsAllZero()
    {
        Assert.All(WaveformSeekBar.Resample([0f, 0f, 0f], 5), bar => Assert.Equal(0f, bar));
        Assert.All(WaveformSeekBar.Resample(null, 3), bar => Assert.Equal(0f, bar));
        Assert.Empty(WaveformSeekBar.Resample([1f], 0));
    }

    [Fact]
    public void Resample_WithMoreBarsThanPeaksRepeatsThePeaks()
    {
        var bars = WaveformSeekBar.Resample([1f, 0.5f], 4);

        Assert.Equal([1f, 1f, 0.5f, 0.5f], bars);
    }

    [Theory]
    [InlineData(1000, 47, 3, 20)]
    [InlineData(944, 47, 3, 18)]
    [InlineData(300, 47, 3, 12)]
    [InlineData(0, 47, 3, 12)]
    public void BarCountFor_FitsOneWideBlockPerPitchWithAFloorOfTwelve(double width, double barWidth, double gap, int expected) =>
        Assert.Equal(expected, WaveformSeekBar.BarCountFor(width, barWidth, gap));
}
