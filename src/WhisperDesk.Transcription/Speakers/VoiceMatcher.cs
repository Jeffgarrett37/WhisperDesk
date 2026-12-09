using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription.Speakers;

/// <summary>
/// Matches the speakers of one transcript to remembered voices and names them. Pure and independent of
/// sherpa-onnx, so it is directly unit-testable.
/// </summary>
public static class VoiceMatcher
{
    /// <summary>
    /// Minimum cosine similarity between a speaker's centroid and a remembered voice for the voice's
    /// name to be applied automatically.
    /// </summary>
    /// <remarks>
    /// The embeddings come from the 3D-Speaker ERes2Net base 16 kHz model (see
    /// <see cref="SpeakerModelManager"/>). Both sides are unit-length centroids, each a mean over many
    /// 30 s embeddings, so they are far steadier than a single clip's embedding. For ERes2Net the same
    /// person typically scores roughly 0.5 to 0.8 between two different recordings and different people
    /// score below about 0.3 to 0.4, so 0.6 leaves a gap on the safe side: a missed match only leaves
    /// the default "Speaker N" name (harmless, and the name is still editable), while a wrong match
    /// would mislabel someone. This value is an informed starting point that has NOT been tuned against
    /// the owner's real recordings; revisit it if real use shows missed or wrong matches.
    /// </remarks>
    public const double AutoNameThreshold = 0.6;

    /// <summary>One speaker chosen to take one remembered voice's name.</summary>
    public sealed record Match(string SpeakerId, Voiceprint Voice, double Similarity);

    /// <summary>
    /// Greedy one-to-one matching: every (speaker, voice) pair at or above <paramref name="threshold"/>
    /// is ranked by similarity, and the best remaining pair is taken until none is left. A voice names at
    /// most one speaker and a speaker takes at most one voice. Ties are broken deterministically (voice
    /// name, then voice id, then speaker id).
    /// </summary>
    public static IReadOnlyList<Match> MatchSpeakers(
        IReadOnlyList<(string SpeakerId, float[] Embedding)> speakers,
        IReadOnlyList<Voiceprint> voices,
        double threshold = AutoNameThreshold)
    {
        ArgumentNullException.ThrowIfNull(speakers);
        ArgumentNullException.ThrowIfNull(voices);

        var pairs = new List<Match>();
        foreach (var (speakerId, embedding) in speakers)
        {
            foreach (var voice in voices)
            {
                if (VoiceMath.CosineSimilarity(embedding, voice.Embedding) is { } similarity && similarity >= threshold)
                {
                    pairs.Add(new Match(speakerId, voice, similarity));
                }
            }
        }

        var ordered = pairs
            .OrderByDescending(pair => pair.Similarity)
            .ThenBy(pair => pair.Voice.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(pair => pair.Voice.Id, StringComparer.Ordinal)
            .ThenBy(pair => pair.SpeakerId, StringComparer.Ordinal);

        var usedSpeakers = new HashSet<string>(StringComparer.Ordinal);
        var usedVoices = new HashSet<string>(StringComparer.Ordinal);
        var chosen = new List<Match>();
        foreach (var pair in ordered)
        {
            if (usedSpeakers.Contains(pair.SpeakerId) || usedVoices.Contains(pair.Voice.Id))
            {
                continue;
            }

            usedSpeakers.Add(pair.SpeakerId);
            usedVoices.Add(pair.Voice.Id);
            chosen.Add(pair);
        }

        return chosen;
    }

    /// <summary>
    /// Names the transcript's still-default speakers from remembered voices, using the in-memory
    /// <see cref="Transcript.SpeakerCentroids"/>. Only <see cref="TranscriptSpeaker.Name"/> changes: segment
    /// speaker ids, text and timings are never touched, the microphone speaker is never renamed, a speaker
    /// that already has a real name keeps it, and a voice whose name is already in use by another speaker
    /// in this transcript is not applied a second time. Returns how many speakers were named.
    /// </summary>
    public static int ApplyNames(Transcript transcript, IReadOnlyList<Voiceprint> voices, double threshold = AutoNameThreshold)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        ArgumentNullException.ThrowIfNull(voices);
        if (voices.Count == 0 || transcript.SpeakerCentroids.Count == 0)
        {
            return 0;
        }

        var takenNames = new HashSet<string>(
            transcript.Speakers
                .Where(speaker => speaker.Source == TranscriptSource.You || !TranscriptSpeakers.IsDefaultName(speaker.Name))
                .Select(speaker => speaker.Name.Trim()),
            StringComparer.OrdinalIgnoreCase);

        var eligibleSpeakers = transcript.Speakers
            .Where(speaker => speaker.Source != TranscriptSource.You
                && TranscriptSpeakers.IsDefaultName(speaker.Name)
                && transcript.SpeakerCentroids.ContainsKey(speaker.Id))
            .Select(speaker => (speaker.Id, transcript.SpeakerCentroids[speaker.Id].Embedding))
            .ToList();
        var eligibleVoices = voices
            .Where(voice => !takenNames.Contains(voice.Name.Trim()))
            .ToList();
        if (eligibleSpeakers.Count == 0 || eligibleVoices.Count == 0)
        {
            return 0;
        }

        var named = 0;
        foreach (var match in MatchSpeakers(eligibleSpeakers, eligibleVoices, threshold))
        {
            var speaker = transcript.Speakers.First(candidate => string.Equals(candidate.Id, match.SpeakerId, StringComparison.Ordinal));
            speaker.Name = match.Voice.Name;
            named++;
        }

        return named;
    }
}
