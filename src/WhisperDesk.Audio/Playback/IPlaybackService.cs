namespace WhisperDesk.Audio.Playback;

public interface IPlaybackService : IAsyncDisposable
{
    event EventHandler? PlaybackChanged;

    bool IsPlaying { get; }

    bool IsPaused { get; }

    TimeSpan Position { get; }

    TimeSpan Duration { get; }

    Task OpenAsync(string filePath, CancellationToken cancellationToken = default);

    Task CloseAsync();

    void Play();

    void Pause();

    void Stop();

    void Seek(TimeSpan position);
}
