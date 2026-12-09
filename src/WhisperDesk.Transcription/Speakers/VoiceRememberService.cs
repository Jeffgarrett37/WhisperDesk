using Microsoft.Extensions.Logging;
using WhisperDesk.Core.Models;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>What "Remember this voice" needs: the transcript, the speaker, and the track to fingerprint if no centroid is cached.</summary>
/// <param name="AudioPath">The source track (computer or imported audio), following the recording's metadata file name. May be null when <paramref name="UseCachedCentroid"/> and one exists.</param>
/// <param name="UseCachedCentroid">Whether <see cref="Transcript.SpeakerCentroids"/> may be trusted (false once the speaker's segments were edited by hand).</param>
public sealed record VoiceRememberRequest(
    Transcript Transcript,
    string SpeakerId,
    string RecordingDirectory,
    string? AudioPath,
    bool UseCachedCentroid);

/// <summary>Saves a transcript speaker's voice fingerprint under the speaker's current name.</summary>
public interface IVoiceRememberService
{
    /// <summary>
    /// Why <paramref name="speaker"/> cannot be remembered right now, or null when it can: the microphone
    /// speaker ("You") is never remembered, and a speaker still named "Speaker N" has no real name to remember.
    /// </summary>
    string? GetBlockedReason(TranscriptSpeaker speaker);

    Task<Voiceprint> RememberAsync(VoiceRememberRequest request, CancellationToken cancellationToken = default);
}

public sealed class VoiceRememberService(
    IAudioPreprocessor preprocessor,
    ISpeakerVoiceExtractor extractor,
    IVoiceprintStore store,
    ISpeakerModelManager speakerModels,
    RecordingStateMachine recordingStateMachine,
    ILogger<VoiceRememberService> logger) : IVoiceRememberService
{
    public string? GetBlockedReason(TranscriptSpeaker speaker)
    {
        ArgumentNullException.ThrowIfNull(speaker);
        if (speaker.Source == TranscriptSource.You)
        {
            return "The microphone is always \"You\" and is not remembered.";
        }

        if (TranscriptSpeakers.IsDefaultName(speaker.Name))
        {
            return "Give this speaker a real name first.";
        }

        return null;
    }

    public async Task<Voiceprint> RememberAsync(VoiceRememberRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (recordingStateMachine.State is RecordingState.Preparing or RecordingState.Recording or RecordingState.Stopping)
        {
            throw new InvalidOperationException("Voices can be remembered only after recording has completely stopped.");
        }

        var speaker = request.Transcript.Speakers.FirstOrDefault(candidate => string.Equals(candidate.Id, request.SpeakerId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException("That speaker is not in this transcript.");
        if (GetBlockedReason(speaker) is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        SpeakerVoiceCentroid? centroid = null;
        if (request.UseCachedCentroid && request.Transcript.SpeakerCentroids.TryGetValue(speaker.Id, out var cached))
        {
            centroid = cached;
        }

        if (centroid is null)
        {
            if (!speakerModels.IsInstalled)
            {
                throw new FileNotFoundException("The speaker models are not installed. Download them in Settings.");
            }

            if (string.IsNullOrWhiteSpace(request.AudioPath))
            {
                throw new InvalidOperationException("This recording has no computer or imported audio to take the voice from.");
            }

            var ranges = request.Transcript.Segments
                .Where(segment => string.Equals(segment.SpeakerId, speaker.Id, StringComparison.Ordinal))
                .Select(segment => new VoiceTimeRange(segment.Start, segment.End))
                .ToList();
            if (ranges.Count == 0)
            {
                throw new InvalidOperationException("This speaker has no segments to take a voice from.");
            }

            await using var prepared = await preprocessor.PrepareAsync(
                request.AudioPath,
                request.RecordingDirectory,
                "voice",
                cancellationToken).ConfigureAwait(false);
            centroid = await extractor.ExtractAsync(prepared.FilePath, ranges, cancellationToken).ConfigureAwait(false);
        }

        if (centroid is null)
        {
            throw new InvalidOperationException("There is not enough clear speech from this speaker to remember their voice.");
        }

        var saved = await store.RememberAsync(speaker.Name, centroid, cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Remembered a voice from recording {RecordingId} using {SampleSeconds:F0}s of speech", request.Transcript.RecordingId, centroid.Seconds);
        return saved;
    }
}
