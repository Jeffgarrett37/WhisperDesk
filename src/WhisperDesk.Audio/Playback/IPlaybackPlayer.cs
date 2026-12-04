using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace WhisperDesk.Audio.Playback;

/// <summary>
/// The slice of the output player that <see cref="PlaybackService"/> uses, so the service can be
/// tested (and its device-change recovery exercised) without audio hardware.
/// </summary>
public interface IPlaybackPlayer : IAsyncDisposable
{
    event EventHandler<StoppedEventArgs>? PlaybackStopped;

    PlaybackState PlaybackState { get; }

    void Init(IWaveProvider waveProvider);

    void Play();

    void Pause();

    void Stop();
}

/// <summary>The production player: a <see cref="WasapiPlayer"/> on the current default output device.</summary>
public sealed class WasapiPlaybackPlayer : IPlaybackPlayer
{
    private readonly WasapiPlayer player;

    public WasapiPlaybackPlayer()
    {
        player = new WasapiPlayerBuilder().WithLatency(150).Build();

        // Re-raise with this wrapper as the sender so PlaybackService can tell which player stopped.
        player.PlaybackStopped += (_, args) => PlaybackStopped?.Invoke(this, args);
    }

    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    public PlaybackState PlaybackState => player.PlaybackState;

    public void Init(IWaveProvider waveProvider) => player.Init(waveProvider);

    public void Play() => player.Play();

    public void Pause() => player.Pause();

    public void Stop() => player.Stop();

    public ValueTask DisposeAsync() => player.DisposeAsync();
}
