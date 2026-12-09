using System.Text.RegularExpressions;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Transcription;

/// <summary>
/// A speaker-attributed run of consecutive segments, as produced by <see cref="TranscriptSpeakers.GroupIntoTurns"/>.
/// This is the single source of truth for how the Speaker view, copy commands, and Text/Markdown
/// exports collapse segments into paragraphs, so all three stay in agreement.
/// </summary>
public sealed record SpeakerTurn(
    string SpeakerId,
    string SpeakerName,
    TimeSpan Start,
    TimeSpan End,
    IReadOnlyList<TranscriptSegment> Segments,
    string Text);

/// <summary>
/// Keeps <see cref="Transcript.Speakers"/> consistent with <see cref="TranscriptSegment.SpeakerId"/>
/// and groups a transcript's segments into <see cref="SpeakerTurn"/>s.
/// </summary>
public static partial class TranscriptSpeakers
{
    [GeneratedRegex(@"^Speaker (\d+)$")]
    private static partial Regex SpeakerNamePattern();

    // Case-insensitive on purpose: "speaker 3" typed by hand is still a placeholder, not a real name.
    [GeneratedRegex(@"^Speaker \d+$", RegexOptions.IgnoreCase)]
    private static partial Regex DefaultNamePattern();

    /// <summary>
    /// True for a speaker name that carries no real identity: blank, or the generated "Speaker N".
    /// Only a real name can be remembered as a voice, and only default names are replaced by an
    /// automatic voice match.
    /// </summary>
    public static bool IsDefaultName(string? name) =>
        string.IsNullOrWhiteSpace(name) || DefaultNamePattern().IsMatch(name.Trim());

    /// <summary>
    /// Repairs a transcript in place: a segment whose <c>SpeakerId</c> is null, or whose id is
    /// unknown to <see cref="Transcript.Speakers"/> AND conflicts with the segment's source, is
    /// reset to a source-appropriate default id. An unknown id that fits its source (for example
    /// a freshly generated transcript's diarized <c>imported-2</c>, handed to this method with an
    /// empty <see cref="Transcript.Speakers"/> list) is left alone and gets a
    /// <see cref="TranscriptSpeaker"/> entry created for it, named <c>Speaker N</c> in order of
    /// first appearance. Ids already present in <see cref="Transcript.Speakers"/> are never
    /// touched. Idempotent: calling it again on an already-consistent transcript is a no-op.
    /// </summary>
    public static void EnsureConsistent(Transcript transcript)
    {
        ArgumentNullException.ThrowIfNull(transcript);

        var knownIds = new HashSet<string>(transcript.Speakers.Select(speaker => speaker.Id), StringComparer.Ordinal);
        foreach (var segment in transcript.Segments)
        {
            if (segment.SpeakerId is null)
            {
                segment.SpeakerId = DefaultSpeakerId(segment.Source);
                continue;
            }

            if (!knownIds.Contains(segment.SpeakerId) && !IsIdConsistentWithSource(segment.SpeakerId, segment.Source))
            {
                segment.SpeakerId = DefaultSpeakerId(segment.Source);
            }
        }

        var missingIds = transcript.Segments
            .Where(segment => segment.SpeakerId is not null && !knownIds.Contains(segment.SpeakerId))
            .GroupBy(segment => segment.SpeakerId!, StringComparer.Ordinal)
            .OrderBy(group => group.Min(segment => segment.Start))
            .Select(group => group.Key)
            .ToList();

        if (missingIds.Count == 0)
        {
            return;
        }

        var nextSpeakerNumber = NextSpeakerNumber(transcript.Speakers);
        foreach (var id in missingIds)
        {
            var name = string.Equals(id, "you", StringComparison.Ordinal) ? "You" : $"Speaker {nextSpeakerNumber++}";
            transcript.Speakers.Add(new TranscriptSpeaker { Id = id, Name = name, Source = SourceFromId(id) });
        }
    }

    /// <summary>
    /// Groups <paramref name="transcript"/>'s already time-ordered segments into runs of
    /// consecutive segments sharing the same speaker. Call <see cref="EnsureConsistent"/> first
    /// if segments might have null or dangling <c>SpeakerId</c> values.
    /// </summary>
    public static IReadOnlyList<SpeakerTurn> GroupIntoTurns(Transcript transcript)
    {
        ArgumentNullException.ThrowIfNull(transcript);

        var turns = new List<SpeakerTurn>();
        List<TranscriptSegment>? current = null;
        string? currentSpeakerId = null;

        foreach (var segment in transcript.Segments)
        {
            var speakerId = segment.SpeakerId ?? DefaultSpeakerId(segment.Source);
            if (current is not null && string.Equals(speakerId, currentSpeakerId, StringComparison.Ordinal))
            {
                current.Add(segment);
                continue;
            }

            if (current is not null)
            {
                turns.Add(BuildTurn(transcript, currentSpeakerId!, current));
            }

            currentSpeakerId = speakerId;
            current = [segment];
        }

        if (current is not null)
        {
            turns.Add(BuildTurn(transcript, currentSpeakerId!, current));
        }

        return turns;
    }

    /// <summary>
    /// The next unused "Speaker N" display name for this transcript, for UI-driven additions such
    /// as manually splitting a wrongly merged cluster into a new speaker.
    /// </summary>
    public static string NextSpeakerName(Transcript transcript)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        return $"Speaker {NextSpeakerNumber(transcript.Speakers)}";
    }

    /// <summary>Resolves a speaker id to its display name, falling back to a source-derived label for v1 transcripts or a still-dangling id.</summary>
    public static string ResolveSpeakerName(Transcript transcript, string? speakerId)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        if (speakerId is not null)
        {
            var speaker = transcript.Speakers.FirstOrDefault(candidate => candidate.Id == speakerId);
            if (speaker is not null)
            {
                return speaker.Name;
            }
        }

        return speakerId switch
        {
            "you" => "You",
            not null when speakerId.StartsWith("computer", StringComparison.Ordinal) => "Computer",
            not null when speakerId.StartsWith("imported", StringComparison.Ordinal) => "Imported",
            _ => "Unknown",
        };
    }

    private static SpeakerTurn BuildTurn(Transcript transcript, string speakerId, List<TranscriptSegment> segments)
    {
        var text = string.Join(' ', segments.Select(segment => segment.Text.Trim()).Where(text => text.Length > 0));
        return new SpeakerTurn(
            speakerId,
            ResolveSpeakerName(transcript, speakerId),
            segments[0].Start,
            segments[^1].End,
            segments.ToArray(),
            text);
    }

    private static string DefaultSpeakerId(TranscriptSource source) => source switch
    {
        TranscriptSource.You => "you",
        TranscriptSource.Computer => "computer-1",
        _ => "imported-1",
    };

    /// <summary>
    /// Whether an unknown id is plausibly one this source would have produced, so it should be
    /// kept (and turned into a named speaker) rather than reset to the source default. A
    /// <c>manual-</c> id is a hand-split speaker the UI can create on any source, so it is always
    /// consistent.
    /// </summary>
    private static bool IsIdConsistentWithSource(string id, TranscriptSource source) => source switch
    {
        TranscriptSource.You => string.Equals(id, "you", StringComparison.Ordinal) || id.StartsWith("manual-", StringComparison.Ordinal),
        TranscriptSource.Computer => id.StartsWith("computer-", StringComparison.Ordinal) || id.StartsWith("manual-", StringComparison.Ordinal),
        TranscriptSource.Imported => id.StartsWith("imported-", StringComparison.Ordinal) || id.StartsWith("manual-", StringComparison.Ordinal),
        _ => id.StartsWith("manual-", StringComparison.Ordinal),
    };

    private static TranscriptSource SourceFromId(string id) => id switch
    {
        "you" => TranscriptSource.You,
        _ when id.StartsWith("computer-", StringComparison.Ordinal) => TranscriptSource.Computer,
        _ when id.StartsWith("imported-", StringComparison.Ordinal) => TranscriptSource.Imported,
        _ => TranscriptSource.Computer,
    };

    private static int NextSpeakerNumber(IEnumerable<TranscriptSpeaker> speakers)
    {
        var max = 0;
        foreach (var speaker in speakers)
        {
            var match = SpeakerNamePattern().Match(speaker.Name);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var number))
            {
                max = Math.Max(max, number);
            }
        }

        return max + 1;
    }
}
