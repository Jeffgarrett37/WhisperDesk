using System.Text.Json.Serialization;

namespace WhisperDesk.Transcription.Models;

public sealed class Transcript
{
    public const int CurrentSchemaVersion = 2;

    /// <summary>
    /// Settable (not <c>init</c>) so <see cref="TranscriptRepository"/> can upgrade a loaded
    /// version-1 transcript to <see cref="CurrentSchemaVersion"/> the next time it is saved,
    /// without rewriting the file merely because it was opened.
    /// </summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public required string RecordingId { get; init; }

    public required DateTimeOffset GeneratedAt { get; init; }

    public TranscriptionModel Model { get; init; }

    public required string Language { get; init; }

    public long DurationMs { get; init; }

    public TranscriptStatus Status { get; set; } = TranscriptStatus.Complete;

    public bool Edited { get; set; }

    public List<TranscriptSegment> Segments { get; init; } = [];

    /// <summary>Every speaker referenced by <see cref="Segments"/>' <c>SpeakerId</c>, kept consistent by <see cref="TranscriptSpeakers.EnsureConsistent"/>.</summary>
    public List<TranscriptSpeaker> Speakers { get; init; } = [];

    public List<string> Errors { get; init; } = [];

    /// <summary>
    /// Wall-clock time the whole transcription took, in milliseconds. Optional: absent (null) in files
    /// written before it existed, which the UI shows as a plain "Done". The schema version is unchanged.
    /// </summary>
    public long? TranscriptionElapsedMs { get; init; }

    /// <summary>
    /// The compute backend Whisper actually ran on ("CPU", "Vulkan" or "CUDA"). Optional, like
    /// <see cref="TranscriptionElapsedMs"/>.
    /// </summary>
    public string? ComputeBackend { get; init; }

    /// <summary>
    /// Per-speaker voice fingerprints (speaker id to centroid) produced by the diarization that made this
    /// transcript, so "Remember this voice" and automatic naming need no second embedding pass. In memory
    /// only: it is never written to <c>transcript.json</c> (the schema stays version 2), so it is absent
    /// after the transcript is loaded from disk.
    /// </summary>
    [JsonIgnore]
    public Dictionary<string, SpeakerVoiceCentroid> SpeakerCentroids { get; } = new(StringComparer.Ordinal);
}
