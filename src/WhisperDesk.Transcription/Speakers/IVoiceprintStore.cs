using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// The remembered voices, stored locally as embeddings only (never audio) in
/// <c>%LOCALAPPDATA%\WhisperDesk\Voices\voices.json</c>.
/// </summary>
public interface IVoiceprintStore
{
    Task<IReadOnlyList<Voiceprint>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves <paramref name="centroid"/> under <paramref name="name"/>. When a voice with the same name
    /// (ignoring case) exists, the two are merged by a sample-seconds-weighted average, renormalized.
    /// </summary>
    Task<Voiceprint> RememberAsync(string name, SpeakerVoiceCentroid centroid, CancellationToken cancellationToken = default);

    /// <summary>
    /// Renames a voice. False when the voice does not exist, the name is blank, or another voice already
    /// uses that name (ignoring case).
    /// </summary>
    Task<bool> RenameAsync(string id, string newName, CancellationToken cancellationToken = default);

    /// <summary>Deletes a voice. False when it does not exist.</summary>
    Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default);
}
