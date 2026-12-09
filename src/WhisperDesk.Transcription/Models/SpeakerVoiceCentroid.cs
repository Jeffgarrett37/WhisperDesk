namespace WhisperDesk.Transcription.Models;

/// <summary>
/// A speaker's voice fingerprint: the unit-length mean of the speaker embeddings behind it and how many
/// seconds of speech it was built from. An embedding is a short list of numbers, never audio. Kept in
/// memory only (it is not part of <c>transcript.json</c>) and never logged.
/// </summary>
public sealed record SpeakerVoiceCentroid(float[] Embedding, double Seconds);
