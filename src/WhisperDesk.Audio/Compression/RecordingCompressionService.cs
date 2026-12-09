using Microsoft.Extensions.Logging;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Audio.Compression;

/// <inheritdoc />
/// <remarks>
/// Per file: encode to <c>&lt;stem&gt;.part.flac</c>, decode it back and verify it, rename to <c>&lt;stem&gt;.flac</c>,
/// save <c>recording.json</c> (atomic temp-file rename) with the new name, and only then delete the WAV. A
/// crash leaves either a stray part file or both files; the metadata always names the authoritative one and
/// the next pass tidies up. Audio and transcript text never reach the log.
/// </remarks>
public sealed class RecordingCompressionService(
    IRecordingStorage storage,
    IFlacCodec codec,
    ILogger<RecordingCompressionService> logger,
    TimeProvider? timeProvider = null,
    TimeSpan? gatePollInterval = null) : IRecordingCompressionService, IDisposable
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly TimeSpan pollInterval = gatePollInterval ?? TimeSpan.FromMilliseconds(200);
    private readonly SemaphoreSlim runLock = new(1, 1);
    private bool loggedEncoderUnavailable;

    public event EventHandler<RecordingFilesChangedEventArgs>? RecordingFilesChanged;

    public void Dispose() => runLock.Dispose();

    public async Task<CompressionRunResult> RunAsync(int olderThanDays, ICompressionActivityGate gate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gate);
        if (!codec.IsAvailable)
        {
            if (!loggedEncoderUnavailable)
            {
                loggedEncoderUnavailable = true;
                logger.LogInformation("Recording compression skipped: no FLAC encoder is available on this PC");
            }

            return CompressionRunResult.EncoderUnavailable;
        }

        await runLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await RunCoreAsync(RecordingCompressionPolicy.ClampDays(olderThanDays), gate, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            runLock.Release();
        }
    }

    private async Task<CompressionRunResult> RunCoreAsync(int days, ICompressionActivityGate gate, CancellationToken cancellationToken)
    {
        var counters = new Counters();
        if (!gate.IsIdle)
        {
            return counters.ToResult(interrupted: true);
        }

        using var runCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var watcherStop = new CancellationTokenSource();
        var watch = new Watch();
        var watcher = WatchAsync(gate, watch, runCancellation, pollInterval, watcherStop.Token);
        var interrupted = false;
        try
        {
            var recordings = await storage.GetHistoryAsync(runCancellation.Token).ConfigureAwait(false);
            foreach (var recording in recordings.OrderBy(item => item.Metadata.CreatedAt))
            {
                runCancellation.Token.ThrowIfCancellationRequested();
                RemoveStrayFiles(recording);
                var targets = RecordingCompressionPolicy.SelectTargets(recording.Metadata, clock.GetUtcNow(), days);
                if (targets.Count == 0 || string.Equals(gate.OpenRecordingId, recording.Metadata.Id, StringComparison.Ordinal))
                {
                    continue;
                }

                using var recordingCancellation = CancellationTokenSource.CreateLinkedTokenSource(runCancellation.Token);
                watch.Begin(recording.Metadata.Id, recordingCancellation);
                var compressedHere = 0;
                try
                {
                    foreach (var target in targets)
                    {
                        recordingCancellation.Token.ThrowIfCancellationRequested();
                        var outcome = await CompressFileAsync(recording, target, recordingCancellation.Token).ConfigureAwait(false);
                        switch (outcome.Status)
                        {
                            case FileStatus.Compressed:
                                compressedHere++;
                                counters.FilesCompressed++;
                                counters.BytesSaved += outcome.BytesSaved;
                                break;
                            case FileStatus.Failed:
                                counters.FilesFailed++;
                                break;
                        }
                    }
                }
                catch (OperationCanceledException) when (!runCancellation.IsCancellationRequested)
                {
                    // Only this recording was opened by the user mid-run: leave it for a later pass.
                    logger.LogInformation("Compression of recording {RecordingId} skipped: it was opened", recording.Metadata.Id);
                }
                finally
                {
                    watch.End();
                    if (compressedHere > 0)
                    {
                        counters.RecordingsCompressed++;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The watcher saw the application become busy; everything in flight was rolled back.
            interrupted = true;
            logger.LogInformation("Recording compression paused: WhisperDesk became busy");
        }
        finally
        {
            await watcherStop.CancelAsync().ConfigureAwait(false);
            await watcher.ConfigureAwait(false);
        }

        if (counters.FilesCompressed > 0 || counters.FilesFailed > 0)
        {
            logger.LogInformation(
                "Recording compression finished: {Files} file(s) in {Recordings} recording(s) compressed, {Saved} bytes saved, {Failed} failed",
                counters.FilesCompressed,
                counters.RecordingsCompressed,
                counters.BytesSaved,
                counters.FilesFailed);
        }

        return counters.ToResult(interrupted);
    }

    /// <summary>Compresses one file; a failed or skipped file is left exactly as it was.</summary>
    private async Task<FileOutcome> CompressFileAsync(RecordingCatalogItem recording, CompressionTarget target, CancellationToken cancellationToken)
    {
        var directory = recording.DirectoryPath;
        var wavPath = Path.Combine(directory, target.WavFileName);
        var flacPath = Path.Combine(directory, target.FlacFileName);
        var partPath = Path.Combine(directory, RecordingCompressionPolicy.PartNameFor(target.WavFileName));
        if (!File.Exists(wavPath))
        {
            return FileOutcome.Skipped;
        }

        var movedToFinalName = false;
        try
        {
            TryDelete(partPath);
            await RunOnLowPriorityThreadAsync(() => codec.Encode(wavPath, partPath, cancellationToken)).ConfigureAwait(false);
            await RunOnLowPriorityThreadAsync(() => codec.Verify(wavPath, partPath, cancellationToken)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            // The WAV is authoritative until the metadata says otherwise, so any FLAC already at the final
            // name (left by a crash) is replaced by this verified one.
            File.Move(partPath, flacPath, overwrite: true);
            movedToFinalName = true;

            var metadataFile = new RecordingPaths(recording.Metadata.Id, directory).MetadataFile;
            var current = await storage.TryLoadMetadataAsync(metadataFile, CancellationToken.None).ConfigureAwait(false);
            if (current is null || current.State != RecordingState.Completed ||
                !string.Equals(CurrentWavName(current, target.Track), target.WavFileName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The recording's metadata changed while its audio was being compressed.");
            }

            switch (target.Track)
            {
                case CompressionTrack.Microphone:
                    current.Microphone.File = target.FlacFileName;
                    break;
                case CompressionTrack.Computer:
                    current.ComputerAudio.File = target.FlacFileName;
                    break;
                default:
                    current.MixFile = target.FlacFileName;
                    break;
            }

            await storage.SaveMetadataAsync(new RecordingPaths(current.Id, directory), current, CancellationToken.None).ConfigureAwait(false);
            movedToFinalName = false;

            var wavLength = new FileInfo(wavPath).Length;
            var flacLength = new FileInfo(flacPath).Length;
            TryDelete(wavPath);
            RaiseFilesChanged(current.Id, target, current);
            return new FileOutcome(FileStatus.Compressed, Math.Max(0, wavLength - flacLength));
        }
        catch (OperationCanceledException)
        {
            RollBack(partPath, flacPath, movedToFinalName);
            throw;
        }
        catch (Exception exception)
        {
            RollBack(partPath, flacPath, movedToFinalName);
            logger.LogWarning(
                exception,
                "Compressing {Track} of recording {RecordingId} failed; the WAV and metadata were left unchanged",
                target.Track,
                recording.Metadata.Id);
            return new FileOutcome(FileStatus.Failed, 0);
        }
    }

    private static string? CurrentWavName(RecordingMetadata metadata, CompressionTrack track) => track switch
    {
        CompressionTrack.Microphone => metadata.Microphone.File,
        CompressionTrack.Computer => metadata.ComputerAudio.File,
        _ => metadata.MixFile,
    };

    private void RaiseFilesChanged(string recordingId, CompressionTarget target, RecordingMetadata metadata)
    {
        try
        {
            RecordingFilesChanged?.Invoke(
                this,
                new RecordingFilesChangedEventArgs(
                    recordingId,
                    target.Track == CompressionTrack.Microphone ? metadata.Microphone.File : null,
                    target.Track == CompressionTrack.Computer ? metadata.ComputerAudio.File : null,
                    target.Track == CompressionTrack.Mix ? metadata.MixFile : null));
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "A compression listener failed for recording {RecordingId}", recordingId);
        }
    }

    private static void RollBack(string partPath, string flacPath, bool movedToFinalName)
    {
        TryDelete(partPath);
        if (movedToFinalName)
        {
            // The metadata was never switched, so the WAV is still the recording's audio.
            TryDelete(flacPath);
        }
    }

    /// <summary>
    /// Housekeeping that the metadata makes safe: unfinished encodes are deleted, and a WAV that sits next to
    /// the FLAC the metadata names (a crash between the metadata save and the WAV delete) is deleted.
    /// </summary>
    private void RemoveStrayFiles(RecordingCatalogItem recording)
    {
        try
        {
            foreach (var part in Directory.EnumerateFiles(recording.DirectoryPath, "*" + RecordingCompressionPolicy.PartSuffix))
            {
                TryDelete(part);
            }

            var metadata = recording.Metadata;
            foreach (var name in new[] { metadata.Microphone.File, metadata.ComputerAudio.File, metadata.MixFile })
            {
                if (string.IsNullOrWhiteSpace(name) ||
                    !string.Equals(Path.GetExtension(name), ".flac", StringComparison.OrdinalIgnoreCase) ||
                    !File.Exists(Path.Combine(recording.DirectoryPath, name)))
                {
                    continue;
                }

                var siblingName = Path.ChangeExtension(name, ".wav");
                if (string.Equals(siblingName, metadata.ImportedAudio?.ManagedFile, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var sibling = Path.Combine(recording.DirectoryPath, siblingName);
                if (File.Exists(sibling))
                {
                    TryDelete(sibling);
                    logger.LogInformation("Removed a leftover WAV beside its FLAC in recording {RecordingId}", metadata.Id);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Tidying stray compression files in recording {RecordingId} failed", recording.Metadata.Id);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>One file at a time on a dedicated below-normal-priority thread, so the work never competes with a recording or the UI.</summary>
    private static Task RunOnLowPriorityThreadAsync(Action work)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                work();
                completion.SetResult();
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        })
        {
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
            Name = "WhisperDesk FLAC compression",
        };
        thread.Start();
        return completion.Task;
    }

    /// <summary>
    /// Polls the gate. When the application stops being idle the whole run is canceled; when the user opens
    /// the recording being compressed only that recording's work is canceled.
    /// </summary>
    private static async Task WatchAsync(
        ICompressionActivityGate gate,
        Watch watch,
        CancellationTokenSource runCancellation,
        TimeSpan interval,
        CancellationToken stop)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false))
            {
                if (!gate.IsIdle)
                {
                    await runCancellation.CancelAsync().ConfigureAwait(false);
                    return;
                }

                if (watch.IsOpen(gate.OpenRecordingId))
                {
                    await watch.CancelCurrentAsync().ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The run finished first.
        }
        catch (ObjectDisposedException)
        {
            // The run finished and disposed its sources between ticks.
        }
    }

    private enum FileStatus
    {
        Compressed,
        Failed,
        Skipped,
    }

    private readonly record struct FileOutcome(FileStatus Status, long BytesSaved)
    {
        public static FileOutcome Skipped { get; } = new(FileStatus.Skipped, 0);
    }

    private sealed class Counters
    {
        public int RecordingsCompressed;
        public int FilesCompressed;
        public int FilesFailed;
        public long BytesSaved;

        public CompressionRunResult ToResult(bool interrupted) =>
            new(RecordingsCompressed, FilesCompressed, FilesFailed, BytesSaved, true, interrupted);
    }

    /// <summary>The recording currently being compressed and the source that cancels just its work.</summary>
    private sealed class Watch
    {
        private readonly object sync = new();
        private string? recordingId;
        private CancellationTokenSource? cancellation;

        public void Begin(string id, CancellationTokenSource source)
        {
            lock (sync)
            {
                recordingId = id;
                cancellation = source;
            }
        }

        public void End()
        {
            lock (sync)
            {
                recordingId = null;
                cancellation = null;
            }
        }

        public bool IsOpen(string? openRecordingId)
        {
            lock (sync)
            {
                return recordingId is not null && string.Equals(recordingId, openRecordingId, StringComparison.Ordinal);
            }
        }

        public Task CancelCurrentAsync()
        {
            CancellationTokenSource? source;
            lock (sync)
            {
                source = cancellation;
            }

            try
            {
                return source?.CancelAsync() ?? Task.CompletedTask;
            }
            catch (ObjectDisposedException)
            {
                return Task.CompletedTask;
            }
        }
    }
}
