using Microsoft.Extensions.Logging.Abstractions;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using WhisperDesk.Audio.Playback;

namespace WhisperDesk.Tests;

public sealed class PlaybackServiceTests
{
    private static string WriteWav(TemporaryDirectory directory)
    {
        var path = Path.Combine(directory.Path, "test.wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(48_000, 2));
        writer.WriteSamples(new float[48_000 * 2 * 2], 0, 48_000 * 2 * 2);
        return path;
    }

    private static async Task<bool> WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        return condition();
    }

    [Fact]
    public async Task DeviceInvalidated_RebuildsPlayerOnCurrentDevice_KeepsPositionAndStaysPaused()
    {
        using var directory = new TemporaryDirectory();
        var players = new List<FakePlaybackPlayer>();
        var service = new PlaybackService(NullLogger<PlaybackService>.Instance, () =>
        {
            var created = new FakePlaybackPlayer();
            players.Add(created);
            return created;
        });
        await service.OpenAsync(WriteWav(directory));
        service.Seek(TimeSpan.FromSeconds(1));
        service.Play();
        var changed = 0;
        service.PlaybackChanged += (_, _) => Interlocked.Increment(ref changed);
        var before = service.Position;

        players[0].Fault(new AudioDeviceDisconnectedException(unchecked((int)0x88890004)));

        Assert.True(await WaitForAsync(() => players.Count == 2));
        Assert.True(await WaitForAsync(() => players[0].Disposed));
        Assert.Equal(1, players[1].InitCalls);
        Assert.False(service.IsPlaying);
        Assert.True(service.IsPaused);
        Assert.Equal(before, service.Position);
        Assert.True(changed > 0);

        service.Play();
        Assert.Equal(1, players[1].PlayCalls);
        await service.DisposeAsync();
    }

    [Fact]
    public async Task DeviceInvalidated_NoDeviceAvailable_PlayRetriesTheRebuild()
    {
        using var directory = new TemporaryDirectory();
        var players = new List<FakePlaybackPlayer>();
        var failNext = false;
        var service = new PlaybackService(NullLogger<PlaybackService>.Instance, () =>
        {
            if (failNext)
            {
                throw new InvalidOperationException("no output device");
            }

            var created = new FakePlaybackPlayer();
            players.Add(created);
            return created;
        });
        await service.OpenAsync(WriteWav(directory));
        failNext = true;

        players[0].Fault(new AudioDeviceDisconnectedException(unchecked((int)0x88890004)));
        Assert.True(await WaitForAsync(() => players[0].Disposed));
        service.Play();
        Assert.Equal(0, players[0].PlayCalls);

        failNext = false;
        service.Play();

        Assert.Equal(2, players.Count);
        Assert.Equal(1, players[1].PlayCalls);
        await service.DisposeAsync();
    }

    [Fact]
    public async Task OtherErrors_DoNotRebuildThePlayer()
    {
        using var directory = new TemporaryDirectory();
        var players = new List<FakePlaybackPlayer>();
        var service = new PlaybackService(NullLogger<PlaybackService>.Instance, () =>
        {
            var created = new FakePlaybackPlayer();
            players.Add(created);
            return created;
        });
        await service.OpenAsync(WriteWav(directory));

        players[0].Fault(new InvalidOperationException("unrelated"));
        await Task.Delay(100);

        Assert.Single(players);
        Assert.False(players[0].Disposed);
        await service.DisposeAsync();
    }

    [Fact]
    public async Task ClosingWhileRecoveryPending_DoesNotLeakAReplacementPlayer()
    {
        using var directory = new TemporaryDirectory();
        var players = new List<FakePlaybackPlayer>();
        var service = new PlaybackService(NullLogger<PlaybackService>.Instance, () =>
        {
            var created = new FakePlaybackPlayer();
            players.Add(created);
            return created;
        });
        await service.OpenAsync(WriteWav(directory));
        await service.CloseAsync();

        // A late device-invalidated event from a player the service has already let go of.
        players[0].Fault(new AudioDeviceDisconnectedException(unchecked((int)0x88890004)));
        await Task.Delay(100);

        Assert.Single(players);
    }

    private sealed class FakePlaybackPlayer : IPlaybackPlayer
    {
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public PlaybackState PlaybackState { get; private set; } = PlaybackState.Stopped;

        public int InitCalls { get; private set; }

        public int PlayCalls { get; private set; }

        public bool Disposed { get; private set; }

        public void Init(IWaveProvider waveProvider) => InitCalls++;

        public void Play()
        {
            PlayCalls++;
            PlaybackState = PlaybackState.Playing;
        }

        public void Pause() => PlaybackState = PlaybackState.Paused;

        public void Stop() => PlaybackState = PlaybackState.Stopped;

        public void Fault(Exception exception)
        {
            PlaybackState = PlaybackState.Stopped;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs(exception));
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
