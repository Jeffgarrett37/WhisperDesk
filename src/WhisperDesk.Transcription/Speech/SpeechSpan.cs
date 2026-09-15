namespace WhisperDesk.Transcription.Speech;

/// <summary>
/// An absolute time span, relative to the start of a track, believed to contain speech.
/// </summary>
public readonly record struct SpeechSpan(TimeSpan Start, TimeSpan End)
{
    public TimeSpan Duration => End - Start;
}
