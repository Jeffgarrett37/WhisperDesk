using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Transcription.Search;

/// <summary>
/// <see cref="ITranscriptSearchIndex"/> backed by an <see cref="ImmutableDictionary{TKey,TValue}"/>
/// snapshot swapped under a lock, so <see cref="Search"/> can read it without locking. Loads
/// changed transcripts up to four at a time; a per-file read failure is logged at Warning with the
/// recording id only — never transcript text — and that recording is simply left unindexed.
/// </summary>
public sealed class TranscriptSearchIndex(ITranscriptRepository repository, ILogger<TranscriptSearchIndex> logger) : ITranscriptSearchIndex, IDisposable
{
    private const string TranscriptFileName = "transcript.json";
    private const int MaxParallelism = 4;

    private readonly Lock gate = new();
    private readonly SemaphoreSlim refreshGate = new(1, 1);
    private volatile ImmutableDictionary<string, IndexedTranscript> snapshot = ImmutableDictionary<string, IndexedTranscript>.Empty;
    private volatile bool isReady;

    public bool IsReady => isReady;

    public void Dispose() => refreshGate.Dispose();

    public async Task RefreshAsync(IReadOnlyList<RecordingCatalogItem> recordings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recordings);

        // Serialized so a slow full refresh cannot overwrite a newer single-recording update.
        await refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await RefreshCoreAsync(recordings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            refreshGate.Release();
        }
    }

    private async Task RefreshCoreAsync(IReadOnlyList<RecordingCatalogItem> recordings, CancellationToken cancellationToken)
    {
        var previous = snapshot;
        var builder = ImmutableDictionary.CreateBuilder<string, IndexedTranscript>();
        var toLoad = new List<RecordingCatalogItem>();

        foreach (var recording in recordings)
        {
            var fingerprint = TryGetFingerprint(recording.DirectoryPath);
            if (fingerprint is null)
            {
                // No transcript.json (yet, or ever) for this recording: nothing to index.
                continue;
            }

            if (previous.TryGetValue(recording.Metadata.Id, out var existing) && existing.Fingerprint.Equals(fingerprint.Value))
            {
                builder[recording.Metadata.Id] = existing;
            }
            else
            {
                toLoad.Add(recording);
            }
        }

        if (toLoad.Count > 0)
        {
            var builderLock = new object();
            await Parallel.ForEachAsync(
                toLoad,
                new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism, CancellationToken = cancellationToken },
                async (recording, token) =>
                {
                    var indexed = await TryLoadAsync(recording, token).ConfigureAwait(false);
                    if (indexed is not null)
                    {
                        lock (builderLock)
                        {
                            builder[recording.Metadata.Id] = indexed;
                        }
                    }
                }).ConfigureAwait(false);
        }

        lock (gate)
        {
            snapshot = builder.ToImmutable();
        }

        isReady = true;
    }

    public async Task RefreshRecordingAsync(RecordingCatalogItem recording, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recording);

        await refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var indexed = await TryLoadAsync(recording, cancellationToken).ConfigureAwait(false);

            lock (gate)
            {
                snapshot = indexed is null
                    ? snapshot.Remove(recording.Metadata.Id)
                    : snapshot.SetItem(recording.Metadata.Id, indexed);
            }
        }
        finally
        {
            refreshGate.Release();
        }
    }

    public IReadOnlyList<TranscriptSearchHit> Search(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var current = snapshot;
        var hits = new List<TranscriptSearchHit>();
        foreach (var (recordingId, indexed) in current)
        {
            var hit = TranscriptSearch.Find(recordingId, indexed.Segments, query);
            if (hit is not null)
            {
                hits.Add(hit);
            }
        }

        return hits;
    }

    private async Task<IndexedTranscript?> TryLoadAsync(RecordingCatalogItem recording, CancellationToken cancellationToken)
    {
        var fingerprint = TryGetFingerprint(recording.DirectoryPath);
        if (fingerprint is null)
        {
            return null;
        }

        try
        {
            var transcript = await repository.TryLoadAsync(recording.DirectoryPath, cancellationToken).ConfigureAwait(false);
            if (transcript is null)
            {
                logger.LogWarning("Skipping unreadable transcript while indexing recording {RecordingId}.", recording.Metadata.Id);
                return null;
            }

            var segments = transcript.Segments
                .Select(segment => new IndexedSegment(segment.Id, segment.Start, segment.Text))
                .ToArray();
            return new IndexedTranscript(fingerprint.Value, segments);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Failed to index transcript for recording {RecordingId}.", recording.Metadata.Id);
            return null;
        }
    }

    private static Fingerprint? TryGetFingerprint(string recordingDirectory)
    {
        var info = new FileInfo(Path.Combine(recordingDirectory, TranscriptFileName));
        return info.Exists ? new Fingerprint(info.LastWriteTimeUtc, info.Length) : null;
    }

    private readonly record struct Fingerprint(DateTime LastWriteTimeUtc, long Length);

    private sealed record IndexedTranscript(Fingerprint Fingerprint, IReadOnlyList<IndexedSegment> Segments);
}
