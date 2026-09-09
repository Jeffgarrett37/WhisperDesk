using System.Globalization;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Tests;

public sealed class TranscriptTests
{
    [Fact]
    public async Task Repository_RoundTripsCurrentSchemaAndEditableText()
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();
        var transcript = CreateTranscript();
        transcript.Segments[0].Text = "Edited text";
        transcript.Edited = true;

        await repository.SaveAsync(temporary.Path, transcript);
        var loaded = await repository.TryLoadAsync(temporary.Path);

        Assert.NotNull(loaded);
        Assert.Equal(Transcript.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.True(loaded.Edited);
        Assert.Equal("Generated text", loaded.Segments[0].OriginalText);
        Assert.Equal("Edited text", loaded.Segments[0].Text);
    }

    [Fact]
    public async Task Repository_ReturnsNullForMalformedOrUnsupportedTranscript()
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();
        await File.WriteAllTextAsync(Path.Combine(temporary.Path, "transcript.json"), "{ not-json }");
        Assert.Null(await repository.TryLoadAsync(temporary.Path));

        await File.WriteAllTextAsync(
            Path.Combine(temporary.Path, "transcript.json"),
            "{\"schemaVersion\":99,\"recordingId\":\"r\",\"generatedAt\":\"2026-09-09T00:00:00Z\",\"language\":\"auto\"}");
        Assert.Null(await repository.TryLoadAsync(temporary.Path));
    }

    [Theory]
    [InlineData(TranscriptStatus.Complete)]
    [InlineData(TranscriptStatus.Partial)]
    public async Task Repository_TryGetStatusAsync_ReturnsStatusWithoutFullDeserialization(TranscriptStatus status)
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();
        var transcript = CreateTranscript();
        transcript.Status = status;
        await repository.SaveAsync(temporary.Path, transcript);

        var result = await repository.TryGetStatusAsync(temporary.Path);

        Assert.Equal(status, result);
    }

    [Fact]
    public async Task Repository_TryGetStatusAsync_ReturnsNullWhenMissing()
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();

        Assert.Null(await repository.TryGetStatusAsync(temporary.Path));
    }

    [Fact]
    public async Task Repository_TryGetStatusAsync_ReturnsNullForCorruptOrWrongSchema()
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();
        await File.WriteAllTextAsync(Path.Combine(temporary.Path, "transcript.json"), "{ not-json }");
        Assert.Null(await repository.TryGetStatusAsync(temporary.Path));

        await File.WriteAllTextAsync(
            Path.Combine(temporary.Path, "transcript.json"),
            "{\"schemaVersion\":99,\"status\":\"Complete\"}");
        Assert.Null(await repository.TryGetStatusAsync(temporary.Path));
    }

    [Theory]
    [InlineData("{\"schemaVersion\":\"1\",\"status\":\"Complete\"}")]
    [InlineData("{\"schemaVersion\":1,\"status\":42}")]
    [InlineData("{\"schemaVersion\":1.5,\"status\":\"Complete\"}")]
    public async Task Repository_TryGetStatusAsync_ReturnsNullForWrongJsonType(string content)
    {
        using var temporary = new TemporaryDirectory();
        var repository = new TranscriptRepository();
        await File.WriteAllTextAsync(Path.Combine(temporary.Path, "transcript.json"), content);

        // Must not throw: schemaVersion/status present but the wrong JSON type (e.g. hand-edited)
        // used to escape TryGetStatusAsync's catch clauses and break the whole library refresh.
        Assert.Null(await repository.TryGetStatusAsync(temporary.Path));
    }

    [Fact]
    public void Merger_OrdersTimestampsAndPreservesOverlaps()
    {
        var microphone = new[]
        {
            Segment("m2", TranscriptSource.You, 10, 15),
            Segment("m1", TranscriptSource.You, 3, 8),
        };
        var computer = new[]
        {
            Segment("c1", TranscriptSource.Computer, 6, 12),
        };

        var merged = TranscriptMerger.Merge(microphone, computer);

        Assert.Equal(["m1", "c1", "m2"], merged.Select(segment => segment.Id));
        Assert.True(merged[0].End > merged[1].Start);
        Assert.True(merged[1].End > merged[2].Start);
    }

    [Fact]
    public void Merger_AllowsEitherSourceToBeMissing()
    {
        var microphoneOnly = TranscriptMerger.Merge([Segment("m", TranscriptSource.You, 0, 1)], null);
        var computerOnly = TranscriptMerger.Merge(null, [Segment("c", TranscriptSource.Computer, 0, 1)]);

        Assert.Equal(TranscriptSource.You, Assert.Single(microphoneOnly).Source);
        Assert.Equal(TranscriptSource.Computer, Assert.Single(computerOnly).Source);
    }

    private static Transcript CreateTranscript() => new()
    {
        RecordingId = "recording-1",
        GeneratedAt = DateTimeOffset.Parse("2026-09-09T12:00:00Z", CultureInfo.InvariantCulture),
        Model = TranscriptionModel.SmallEn,
        Language = "auto",
        DurationMs = 12_000,
        Segments = [Segment("one", TranscriptSource.You, 1, 2)],
    };

    private static TranscriptSegment Segment(string id, TranscriptSource source, double start, double end) => new()
    {
        Id = id,
        Source = source,
        Start = TimeSpan.FromSeconds(start),
        End = TimeSpan.FromSeconds(end),
        OriginalText = "Generated text",
        Text = "Generated text",
    };
}
