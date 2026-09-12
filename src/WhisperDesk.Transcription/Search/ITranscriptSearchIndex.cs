using WhisperDesk.Core.Models;

namespace WhisperDesk.Transcription.Search;

/// <summary>
/// An in-memory, fingerprint-invalidated index over every recording's <c>transcript.json</c>,
/// used to answer "search names and transcripts" queries without reading disk on every keystroke.
/// Never persisted; rebuilt from <see cref="ITranscriptRepository"/> as recordings change.
/// </summary>
public interface ITranscriptSearchIndex
{
    /// <summary><see langword="false"/> until the first <see cref="RefreshAsync"/> completes.</summary>
    bool IsReady { get; }

    /// <summary>
    /// Rebuilds the index for exactly <paramref name="recordings"/>: a recording whose
    /// <c>transcript.json</c> fingerprint (<c>LastWriteTimeUtc</c>, length) is unchanged keeps its
    /// existing entry, a new or changed one is re-read, and a recording absent from the list is
    /// dropped from the index.
    /// </summary>
    Task RefreshAsync(IReadOnlyList<RecordingCatalogItem> recordings, CancellationToken cancellationToken = default);

    /// <summary>Refreshes the index entry for a single recording, e.g. after its transcript is saved.</summary>
    Task RefreshRecordingAsync(RecordingCatalogItem recording, CancellationToken cancellationToken = default);

    /// <summary>Pure lookup over the current snapshot. Returns an empty list for a blank query.</summary>
    IReadOnlyList<TranscriptSearchHit> Search(string query);
}
