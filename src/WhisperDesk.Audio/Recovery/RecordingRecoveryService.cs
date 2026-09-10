using System.Globalization;
using Microsoft.Extensions.Logging;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Audio.Recovery;

public sealed class RecordingRecoveryService(
    IRecordingStorage storage,
    ILogger<RecordingRecoveryService> logger) : IRecordingRecoveryService
{
    private const int BlockAlign = RealtimeSourceWriter.Channels * sizeof(float);

    public async Task<RecordingRecoveryOutcome> RecoverInterruptedRecordingsAsync(CancellationToken cancellationToken = default)
    {
        var interrupted = await storage.GetInterruptedAsync(cancellationToken);
        var recovered = 0;
        var failed = 0;

        foreach (var recording in interrupted)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (await RecoverOneAsync(recording, cancellationToken))
                {
                    recovered++;
                }
                else
                {
                    failed++;
                }
            }
            catch (Exception exception)
            {
                // One bad folder must not abort recovery of the others.
                failed++;
                logger.LogError(exception, "Could not recover interrupted recording at {Directory}", recording.DirectoryPath);
            }
        }

        if (recovered > 0 || failed > 0)
        {
            logger.LogInformation(
                "Startup recovery finished: {Recovered} recovered, {Failed} unrecoverable",
                recovered,
                failed);
        }

        return new RecordingRecoveryOutcome(recovered, failed);
    }

    private async Task<bool> RecoverOneAsync(RecordingCatalogItem recording, CancellationToken cancellationToken)
    {
        var metadata = recording.Metadata;
        var previousState = metadata.State;
        var paths = new RecordingPaths(metadata.Id, recording.DirectoryPath);

        var microphoneFile = RepairSource(recording.DirectoryPath, metadata.Microphone.File, out var microphoneFrames);
        var computerFile = RepairSource(recording.DirectoryPath, metadata.ComputerAudio.File, out var computerFrames);

        var targetFrames = Math.Max(microphoneFrames, computerFrames);
        if (targetFrames <= 0)
        {
            metadata.State = RecordingState.Error;
            metadata.Recovered = true;
            metadata.Errors.Add(FormattableString.Invariant(
                $"Recording was interrupted (state: {previousState}) but no usable source audio was found, so it could not be recovered."));
            await storage.SaveMetadataAsync(paths, metadata, CancellationToken.None);
            logger.LogWarning(
                "Interrupted recording {RecordingId} had no usable source audio; marked Error",
                metadata.Id);
            return false;
        }

        try
        {
            // Reuse the exact pipeline mixer: it clears its buffers each iteration and zero-fills whatever a
            // short source does not supply, so max(...) keeps the longer track whole and pads the shorter.
            await SynchronizedMixWriter.CreateAsync(microphoneFile, computerFile, paths.MixFile, targetFrames, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The source audio existed but could not be re-mixed (e.g. an unexpected source format, or
            // no disk space). Mark the recording as an error so it is not re-attempted on every launch.
            TryDeletePartialMix(paths.MixFile);
            metadata.State = RecordingState.Error;
            metadata.Recovered = true;
            metadata.Errors.Add(FormattableString.Invariant(
                $"Recording was interrupted (state: {previousState}) and could not be recovered: {exception.Message}"));
            await storage.SaveMetadataAsync(paths, metadata, CancellationToken.None);
            logger.LogError(
                exception,
                "Interrupted recording {RecordingId} had source audio but could not be re-mixed; marked Error",
                metadata.Id);
            return false;
        }

        metadata.DurationMs = (long)Math.Round(targetFrames * 1000d / RealtimeSourceWriter.SampleRate);
        metadata.MixFile = Path.GetFileName(paths.MixFile);
        metadata.State = RecordingState.Completed;
        metadata.Recovered = true;
        metadata.Errors.Add(FormattableString.Invariant(
            $"Recording was interrupted (state: {previousState}) and automatically recovered on {DateTimeOffset.Now.ToString("u", CultureInfo.InvariantCulture)}. Source audio headers were repaired and the mix was regenerated."));
        await storage.SaveMetadataAsync(paths, metadata, cancellationToken);

        logger.LogInformation(
            "Recovered interrupted recording {RecordingId}: {DurationMs} ms at {Directory}",
            metadata.Id,
            metadata.DurationMs,
            recording.DirectoryPath);
        return true;
    }

    private static void TryDeletePartialMix(string path)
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

    private string? RepairSource(string directory, string? fileName, out long frames)
    {
        frames = 0;
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var result = WavHeaderRepair.Repair(path, BlockAlign);
            if (result.Status == WavHeaderRepairStatus.Repaired)
            {
                logger.LogInformation("Repaired stale WAV header for {File}", path);
            }

            if (!result.HasAudio)
            {
                return null;
            }

            frames = result.DataByteLength / BlockAlign;
            return path;
        }
        catch (IOException exception)
        {
            logger.LogError(exception, "Could not repair WAV header for {File}", path);
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            logger.LogError(exception, "Could not repair WAV header for {File}", path);
            return null;
        }
    }
}
