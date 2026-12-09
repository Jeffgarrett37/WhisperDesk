namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// One remembered voice: a name and the speaker-embedding centroid (unit length) that identifies it.
/// Embeddings only, never audio. <see cref="SampleSeconds"/> is how much speech the print is built from,
/// and weights it when the same name is remembered again.
/// </summary>
public sealed record Voiceprint(string Id, string Name, float[] Embedding, double SampleSeconds, DateTimeOffset UpdatedAt);
