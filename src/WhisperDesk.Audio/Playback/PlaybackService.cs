using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace WhisperDesk.Audio.Playback;

public sealed class PlaybackService(
    ILogger<PlaybackService> logger,
    Func<IPlaybackPlayer>? playerFactory = null) : IPlaybackService
{
    // AUDCLNT_E_DEVICE_INVALIDATED: the output device was unplugged, disabled, or changed.
    private const int DeviceInvalidated = unchecked((int)0x88890004);

    private readonly Func<IPlaybackPlayer> createPlayer = playerFactory ?? (() => new WasapiPlaybackPlayer());
    private readonly object sync = new();
    private AudioFileReader? reader;
    private TimeStretchSampleProvider? stretcher;
    private IWaveProvider? waveSource;
    private double playbackRate = PlaybackRates.Normal;
    private IPlaybackPlayer? player;
    private bool paused;

    // Set when the output device went away and no replacement player is attached yet.
    private bool needsRebuild;

    public event EventHandler? PlaybackChanged;

    public bool IsPlaying => player?.PlaybackState == PlaybackState.Playing;

    public bool IsPaused => paused;

    public TimeSpan Position => reader?.CurrentTime ?? TimeSpan.Zero;

    public TimeSpan Duration => reader?.TotalTime ?? TimeSpan.Zero;

    public double PlaybackRate
    {
        get => playbackRate;
        set
        {
            var snapped = PlaybackRates.Snap(value);
            lock (sync)
            {
                playbackRate = snapped;
                if (stretcher is not null)
                {
                    stretcher.Rate = snapped;
                }
            }

            PlaybackChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task OpenAsync(string filePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await CloseAsync();
        reader = new AudioFileReader(filePath);

        // reader -> time stretcher (a bit-exact passthrough at 1.0) -> player. The same chain feeds a
        // replacement player after a device change, so the rate and position survive it.
        stretcher = new TimeStretchSampleProvider(reader, playbackRate);
        waveSource = stretcher.ToWaveProvider();
        player = createPlayer();
        player.PlaybackStopped += OnPlaybackStopped;
        player.Init(waveSource);
        paused = false;
        needsRebuild = false;
        logger.LogInformation("Opened recording for playback: {FilePath}", filePath);
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Play()
    {
        if (reader is null)
        {
            return;
        }

        if (needsRebuild && !TryRebuildPlayer())
        {
            return;
        }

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
        if (reader is null)
        {
            return;
        }

        player?.Stop();
        MoveReader(TimeSpan.Zero);
        paused = false;
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Seek(TimeSpan position)
    {
        if (reader is null)
        {
            return;
        }

        MoveReader(position < TimeSpan.Zero
            ? TimeSpan.Zero
            : position > reader.TotalTime ? reader.TotalTime : position);
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Moves the source and clears the stretcher's overlap state in one step, between the audio thread's reads.</summary>
    private void MoveReader(TimeSpan position)
    {
        var current = reader;
        if (current is null)
        {
            return;
        }

        if (stretcher is { } active)
        {
            active.Seek(() => current.CurrentTime = position);
        }
        else
        {
            current.CurrentTime = position;
        }
    }

    public async ValueTask DisposeAsync() => await CloseAsync();

    public async Task CloseAsync()
    {
        if (player is not null)
        {
            player.PlaybackStopped -= OnPlaybackStopped;
            await player.DisposeAsync();
            player = null;
        }

        lock (sync)
        {
            reader?.Dispose();
            reader = null;
            stretcher = null;
            waveSource = null;
            needsRebuild = false;
        }

        paused = false;
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs args)
    {
        paused = false;
        if (args.Exception is not null)
        {
            if (IsDeviceInvalidated(args.Exception) && sender is IPlaybackPlayer dead)
            {
                needsRebuild = true;

                // The event can arrive on the UI or audio thread; rebuilding builds a WASAPI client
                // and disposing the dead one waits on its thread, so do both off this thread. The
                // task observes its own exceptions.
                _ = Task.Run(() => RecoverAfterDeviceChange(dead));
                return;
            }

            logger.LogError(args.Exception, "Playback stopped unexpectedly");
        }

        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool IsDeviceInvalidated(Exception exception) =>
        exception is AudioDeviceDisconnectedException || exception.HResult == DeviceInvalidated;

    private void RecoverAfterDeviceChange(IPlaybackPlayer dead)
    {
        try
        {
            lock (sync)
            {
                if (!ReferenceEquals(player, dead) || reader is null)
                {
                    return;
                }
            }

            var position = Position;
            if (TryRebuildPlayer())
            {
                logger.LogWarning("Playback device changed; playback paused at {Position}", position);
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Playback recovery after a device change failed");
        }
        finally
        {
            PlaybackChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Replaces a dead player with one on the current default output device, initialised over the
    /// existing reader so the position is preserved, and leaves it paused. Returns false (leaving the
    /// service in the rebuild-needed state so the next <see cref="Play"/> retries) when no device
    /// can be opened.
    /// </summary>
    private bool TryRebuildPlayer()
    {
        IPlaybackPlayer? dead;
        lock (sync)
        {
            if (reader is null)
            {
                return false;
            }

            dead = player;
            player = null;
        }

        if (dead is not null)
        {
            dead.PlaybackStopped -= OnPlaybackStopped;
            _ = Task.Run(async () =>
            {
                try
                {
                    await dead.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "Disposing the playback player after a device change failed");
                }
            });
        }

        IPlaybackPlayer? replacement = null;
        try
        {
            replacement = createPlayer();
            lock (sync)
            {
                if (reader is null)
                {
                    // Closed while the replacement was being built.
                    var closedReplacement = replacement;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await closedReplacement.DisposeAsync().ConfigureAwait(false);
                        }
                        catch (Exception disposeException)
                        {
                            logger.LogWarning(disposeException, "Disposing the playback player built after playback closed failed");
                        }
                    });
                    return false;
                }

                replacement.PlaybackStopped += OnPlaybackStopped;
                replacement.Init(waveSource!);
                player = replacement;
                paused = true;
                needsRebuild = false;
            }

            return true;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not reopen playback on the current output device");
            if (replacement is not null)
            {
                replacement.PlaybackStopped -= OnPlaybackStopped;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await replacement.DisposeAsync().ConfigureAwait(false);
                    }
                    catch (Exception disposeException)
                    {
                        logger.LogWarning(disposeException, "Disposing the unusable playback player failed");
                    }
                });
            }

            return false;
        }
    }
}
