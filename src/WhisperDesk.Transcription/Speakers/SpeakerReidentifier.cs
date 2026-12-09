using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

public sealed partial class SpeakerReidentifier(
    IAudioPreprocessor preprocessor,
    ISpeakerDiarizer diarizer,
    ISpeakerModelManager speakerModelManager,
    IAccelerationManager acceleration,
    RecordingStateMachine recordingStateMachine,
    ILogger<SpeakerReidentifier> logger,
    // Optional: without remembered voices the new speakers simply keep their default names.
    IVoiceprintStore? voiceprints = null) : ISpeakerReidentifier
{
    [GeneratedRegex(@"^Speaker \d+$")]
    private static partial Regex DefaultNamePattern();

    public async Task<Transcript> ReidentifyAsync(
        SpeakerReidentificationRequest request,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (recordingStateMachine.State is RecordingState.Preparing or RecordingState.Recording or RecordingState.Stopping)
        {
            throw new InvalidOperationException("Speaker identification is available only after recording has completely stopped.");
        }

        if (request.Source == TranscriptSource.You)
        {
            throw new ArgumentException("The microphone track is always the single speaker \"You\" and is never identified.", nameof(request));
        }

        var singleSpeaker = SingleSpeakerAssignment.Applies(request.ExpectedSpeakerCount);
        if (!singleSpeaker && !speakerModelManager.IsInstalled)
        {
            throw new FileNotFoundException("The speaker models are not installed. Download them in Settings.");
        }

        var result = Clone(request.Transcript);
        var target = result.Segments.Where(segment => segment.Source == request.Source).ToList();
        if (target.Count == 0)
        {
            throw new InvalidOperationException("The transcript has no segments for this source.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var previousIds = target.ToDictionary(segment => segment.Id, segment => segment.SpeakerId, StringComparer.Ordinal);
        foreach (var segment in target)
        {
            segment.SpeakerId = null;
        }

        var mapper = SpeakerClusterIds.CreateMapper(SpeakerClusterIds.PrefixFor(request.Source));
        IReadOnlyDictionary<string, SpeakerVoiceCentroid> centroids = new Dictionary<string, SpeakerVoiceCentroid>();
        if (singleSpeaker)
        {
            SingleSpeakerAssignment.Assign(target, request.Source, mapper);
        }
        else
        {
            await using var prepared = await preprocessor.PrepareAsync(
                request.AudioPath,
                request.RecordingDirectory,
                $"{request.Source.ToString().ToLowerInvariant()}-speakers",
                cancellationToken).ConfigureAwait(false);

            var recordingId = request.Transcript.RecordingId;
            centroids = await SpeakerTrackAssignment.DiarizeAndAssignAsync(
                target,
                request.Source,
                prepared.FilePath,
                request.ExpectedSpeakerCount,
                acceleration.ResolveThreadCount(request.ThreadCount),
                request.MatchThreshold,
                diarizer,
                progress,
                exception => logger.LogWarning(
                    exception,
                    "Speaker identification was canceled; an in-flight chunk finished in the background for recording {RecordingId} and its result was discarded",
                    recordingId),
                mapper,
                cancellationToken).ConfigureAwait(false);
        }

        if (target.All(segment => segment.SpeakerId is null))
        {
            throw new InvalidOperationException("No speakers could be identified in this audio. The transcript was not changed.");
        }

        CarryNamesOver(result, target, previousIds, request.Source);
        TranscriptSpeakers.EnsureConsistent(result);

        // Fresh fingerprints for the new speaker ids, then name any still-default speaker whose voice was
        // remembered. Only speaker names can change here; a name the user chose is carried over and kept.
        foreach (var (speakerId, centroid) in centroids)
        {
            if (result.Speakers.Any(speaker => string.Equals(speaker.Id, speakerId, StringComparison.Ordinal)))
            {
                result.SpeakerCentroids[speakerId] = centroid;
            }
        }

        await ApplyRememberedVoicesAsync(result, cancellationToken).ConfigureAwait(false);

        logger.LogInformation(
            "Speakers re-identified for {Source} in recording {RecordingId}: {SpeakerCount} speaker(s) across {SegmentCount} segment(s); requested {Requested} (0 = automatic)",
            request.Source,
            request.Transcript.RecordingId,
            target.Select(segment => segment.SpeakerId).Distinct().Count(),
            target.Count,
            request.ExpectedSpeakerCount);
        return result;
    }

    private async Task ApplyRememberedVoicesAsync(Transcript result, CancellationToken cancellationToken)
    {
        if (voiceprints is null || result.SpeakerCentroids.Count == 0)
        {
            return;
        }

        try
        {
            var voices = await voiceprints.ListAsync(cancellationToken).ConfigureAwait(false);
            var named = VoiceMatcher.ApplyNames(result, voices);
            if (named > 0)
            {
                logger.LogInformation("{NamedCount} speaker(s) named from remembered voices in recording {RecordingId}", named, result.RecordingId);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Remembered voices could not be applied to recording {RecordingId}", result.RecordingId);
        }
    }

    /// <summary>
    /// Replaces the source's speaker entries with the new ids. A user-chosen name (anything other than the
    /// default "Speaker N") survives when the old speaker that held most of a new speaker's talking time
    /// had it, each old speaker passing its name to at most one new one. Defaults are renumbered by
    /// <see cref="TranscriptSpeakers.EnsureConsistent"/>.
    /// </summary>
    private static void CarryNamesOver(
        Transcript result,
        List<TranscriptSegment> target,
        Dictionary<string, string?> previousIds,
        TranscriptSource source)
    {
        var overlap = new Dictionary<(string NewId, string OldId), double>();
        foreach (var segment in target)
        {
            if (segment.SpeakerId is null || previousIds[segment.Id] is not { } oldId)
            {
                continue;
            }

            var key = (segment.SpeakerId, oldId);
            overlap[key] = overlap.GetValueOrDefault(key) + Math.Max(0.001, (segment.End - segment.Start).TotalSeconds);
        }

        var oldNames = result.Speakers
            .Where(speaker => speaker.Source == source && !DefaultNamePattern().IsMatch(speaker.Name))
            .ToDictionary(speaker => speaker.Id, speaker => speaker.Name, StringComparer.Ordinal);

        var usedOld = new HashSet<string>(StringComparer.Ordinal);
        var named = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in overlap.OrderByDescending(item => item.Value))
        {
            if (named.ContainsKey(pair.Key.NewId) || usedOld.Contains(pair.Key.OldId))
            {
                continue;
            }

            // The pair is the strongest remaining: reserve the old speaker even when it has no custom name.
            usedOld.Add(pair.Key.OldId);
            if (oldNames.TryGetValue(pair.Key.OldId, out var name))
            {
                named[pair.Key.NewId] = name;
            }
        }

        result.Speakers.RemoveAll(speaker => speaker.Source == source);
        foreach (var (id, name) in named.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            result.Speakers.Add(new TranscriptSpeaker { Id = id, Name = name, Source = source });
        }
    }

    private static Transcript Clone(Transcript source) => new()
    {
        SchemaVersion = source.SchemaVersion,
        RecordingId = source.RecordingId,
        GeneratedAt = source.GeneratedAt,
        Model = source.Model,
        Language = source.Language,
        DurationMs = source.DurationMs,
        Status = source.Status,
        Edited = source.Edited,
        Segments = source.Segments.Select(segment => new TranscriptSegment
        {
            Id = segment.Id,
            Source = segment.Source,
            Start = segment.Start,
            End = segment.End,
            OriginalText = segment.OriginalText,
            Text = segment.Text,
            SpeakerId = segment.SpeakerId,
        }).ToList(),
        Speakers = source.Speakers.Select(speaker => new TranscriptSpeaker { Id = speaker.Id, Name = speaker.Name, Source = speaker.Source }).ToList(),
        Errors = [.. source.Errors],
        TranscriptionElapsedMs = source.TranscriptionElapsedMs,
        ComputeBackend = source.ComputeBackend,
    };
}
