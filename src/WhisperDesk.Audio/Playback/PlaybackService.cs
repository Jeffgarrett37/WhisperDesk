using Microsoft.Extensions.Logging;
using NAudio.Wave;

namespace WhisperDesk.Audio.Playback;

public sealed class PlaybackService(ILogger<PlaybackService> logger) : IPlaybackService
{
    private AudioFileReader? reader;
    private WasapiPlayer? player;
    private bool paused;

    public event EventHandler? PlaybackChanged;

    public bool IsPlaying => player?.PlaybackState == PlaybackState.Playing;

    public bool IsPaused => paused;

    public TimeSpan Position => reader?.CurrentTime ?? TimeSpan.Zero;

    public TimeSpan Duration => reader?.TotalTime ?? TimeSpan.Zero;

    public async Task OpenAsync(string filePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await CloseAsync();
        reader = new AudioFileReader(filePath);
        player = new WasapiPlayerBuilder().WithLatency(150).Build();
        player.PlaybackStopped += OnPlaybackStopped;
        player.Init(reader);
        paused = false;
        logger.LogInformation("Opened recording for playback: {FilePath}", filePath);
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Play()
    {
        if (player is null)
        {
            return;
        }

        player.Play();
        paused = false;
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Pause()
    {
        if (player is null || !IsPlaying)
        {
            return;
        }

        player.Pause();
        paused = true;
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        if (player is null || reader is null)
        {
            return;
        }

        player.Stop();
        reader.CurrentTime = TimeSpan.Zero;
        paused = false;
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Seek(TimeSpan position)
    {
        if (reader is null)
        {
            return;
        }

        reader.CurrentTime = position < TimeSpan.Zero
            ? TimeSpan.Zero
            : position > reader.TotalTime ? reader.TotalTime : position;
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public async ValueTask DisposeAsync() => await CloseAsync();

    private async Task CloseAsync()
    {
        if (player is not null)
        {
            player.PlaybackStopped -= OnPlaybackStopped;
            await player.DisposeAsync();
            player = null;
        }

        reader?.Dispose();
        reader = null;
        paused = false;
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs args)
    {
        paused = false;
        if (args.Exception is not null)
        {
            logger.LogError(args.Exception, "Playback stopped unexpectedly");
        }

        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }
}
