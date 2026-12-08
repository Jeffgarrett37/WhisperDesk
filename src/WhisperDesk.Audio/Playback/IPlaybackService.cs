namespace WhisperDesk.Audio.Playback;

public interface IPlaybackService : IAsyncDisposable
{
    event EventHandler? PlaybackChanged;

    bool IsPlaying { get; }

    bool IsPaused { get; }

    TimeSpan Position { get; }

    TimeSpan Duration { get; }

    /// <summary>
    /// Playback speed with the pitch preserved: one of <see cref="PlaybackRates.CycleOrder"/> (other
    /// values snap to the nearest). <see cref="Position"/> and <see cref="Duration"/> stay in source
    /// time. Session-only: the service starts at 1.0 and never persists the value.
    /// </summary>
    double PlaybackRate { get; set; }

    Task OpenAsync(string filePath, CancellationToken cancellationToken = default);

    Task CloseAsync();

    void Play();

    void Pause();

    void Stop();

    void Seek(TimeSpan position);
}
