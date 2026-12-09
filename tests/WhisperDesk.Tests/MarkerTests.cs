using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Audio.Capture;
using WhisperDesk.Audio.Models;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Tests;

public sealed class MarkerMetadataTests
{
    [Fact]
    public async Task Markers_RoundTripThroughRecordingJson()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = CreateMetadata(paths.Id);
        metadata.Markers = [new RecordingMarker(1_500, "Intro"), new RecordingMarker(9_000)];

        await storage.SaveMetadataAsync(paths, metadata);
        var loaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);

        Assert.NotNull(loaded);
        Assert.Equal(2, loaded.Markers.Count);
        Assert.Equal(new RecordingMarker(1_500, "Intro"), loaded.Markers[0]);
        Assert.Equal(new RecordingMarker(9_000, null), loaded.Markers[1]);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(paths.MetadataFile))!.AsObject();
        Assert.Equal(1_500, (long)json["markers"]![0]!["offsetMs"]!);
        Assert.Equal("Intro", (string?)json["markers"]![0]!["label"]);
    }

    [Fact]
    public async Task OldFileWithoutMarkers_LoadsAsEmpty()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        await storage.SaveMetadataAsync(paths, CreateMetadata(paths.Id));
        var json = JsonNode.Parse(await File.ReadAllTextAsync(paths.MetadataFile))!.AsObject();
        json.Remove("markers");
        await File.WriteAllTextAsync(paths.MetadataFile, json.ToJsonString());

        var loaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);

        Assert.NotNull(loaded);
        Assert.Empty(loaded.Markers);
    }

    [Fact]
    public async Task SetMarkers_PersistsEditedLabelsAndDeletes_OrderedAndTrimmed()
    {
        using var temporary = new TemporaryDirectory();
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        var paths = await storage.CreateSessionAsync(DateTimeOffset.Now);
        var metadata = CreateMetadata(paths.Id);
        metadata.Markers = [new RecordingMarker(1_000), new RecordingMarker(2_000, "Two"), new RecordingMarker(3_000, "Three")];
        await storage.SaveMetadataAsync(paths, metadata);
        var item = new RecordingCatalogItem(paths.DirectoryPath, metadata);

        await storage.SetMarkersAsync(item, [new RecordingMarker(3_000, "Three"), new RecordingMarker(1_000, "  Opening  "), new RecordingMarker(2_000, "   ")]);

        var loaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);
        Assert.Equal(
            [new RecordingMarker(1_000, "Opening"), new RecordingMarker(2_000, null), new RecordingMarker(3_000, "Three")],
            loaded!.Markers);

        await storage.SetMarkersAsync(item, [new RecordingMarker(3_000, "Three")]);
        loaded = await storage.TryLoadMetadataAsync(paths.MetadataFile);
        Assert.Equal([new RecordingMarker(3_000, "Three")], loaded!.Markers);
        Assert.Equal(loaded.Markers, item.Metadata.Markers);
    }

    private static RecordingMetadata CreateMetadata(string id) => new()
    {
        Id = id,
        CreatedAt = DateTimeOffset.Now,
        State = RecordingState.Completed,
        Microphone = new MicrophoneMetadata { Enabled = true, DeviceId = "mic-id", FriendlyName = "Test mic" },
        ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
    };
}

public sealed class RecordingServiceMarkerTests
{
    [Fact]
    public async Task AddMarker_IsANoOpUntilRecording_UsesElapsedTime_AndIsSavedAtStop()
    {
        using var temporary = new TemporaryDirectory();
        var factory = new FakeEndpointFactory();
        factory.Add("mic-old");
        var storage = new RecordingStorage(new AppDataPaths(temporary.Path));
        await using var service = new RecordingService(
            storage,
            new RecordingStateMachine(),
            NullLogger<RecordingService>.Instance,
            factory,
            new FakeEndpointProbe());

        Assert.Null(service.AddMarker());
        Assert.Equal(0, service.Progress.MarkerCount);

        await service.StartAsync(new RecordingRequest(new AudioDeviceInfo("mic-old", "Old mic"), ComputerAudioMode.None, null, null));
        await Task.Delay(60);
        var before = service.Progress.Elapsed.TotalMilliseconds;
        var first = service.AddMarker();
        await Task.Delay(60);
        var second = service.AddMarker();
        var after = service.Progress.Elapsed.TotalMilliseconds;

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.InRange(first.OffsetMs, before - 1, after);
        Assert.True(second.OffsetMs > first.OffsetMs);
        Assert.Equal(2, service.Progress.MarkerCount);

        var stopped = await service.StopAsync();
        Assert.NotNull(stopped);
        Assert.Equal([first, second], stopped.Metadata.Markers);
        var saved = await storage.TryLoadMetadataAsync(Path.Combine(stopped.DirectoryPath, "recording.json"));
        Assert.Equal([first, second], saved!.Markers);
        Assert.Null(service.AddMarker());
    }
}

public sealed class MarkerViewModelTests
{
    private static readonly AudioDeviceInfo Mic = new("mic-1", "Mic");

    [Fact]
    public async Task AddMarker_IsANoOpWhenNotRecording_AndCountsWhileRecording()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.SelectedMicrophone = Mic;

        fixture.ViewModel.AddMarkerCommand.Execute(null);
        Assert.Empty(fixture.RecordingService.Markers);
        Assert.False(fixture.ViewModel.CanAddMarker);

        await fixture.ViewModel.ToggleRecordingCommand.ExecuteAsync(null);
        fixture.RecordingService.ProgressOverride = new RecordingProgress(
            RecordingState.Recording, TimeSpan.FromSeconds(12.5), 0f, 0f, true, false, "Recording", null);
        Assert.True(fixture.ViewModel.CanAddMarker);

        fixture.ViewModel.AddMarkerCommand.Execute(null);
        fixture.RecordingService.ProgressOverride = fixture.RecordingService.ProgressOverride with { Elapsed = TimeSpan.FromSeconds(20) };
        fixture.ViewModel.AddMarkerCommand.Execute(null);

        Assert.Equal([12_500L, 20_000L], fixture.RecordingService.Markers.Select(marker => marker.OffsetMs));
        Assert.Equal(2, fixture.ViewModel.MarkerCount);
        Assert.Equal("2 markers", fixture.ViewModel.MarkerCountText);
    }

    [Fact]
    public async Task CompletedRecording_ListsMarkers_SeeksOnClick_AndPersistsLabelEditsAndDeletes()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Marked");
        recording.Metadata.Markers = [new RecordingMarker(2_000, "Setup"), new RecordingMarker(1_000)];
        await fixture.Storage.SaveMetadataAsync(new RecordingPaths(recording.Metadata.Id, recording.DirectoryPath), recording.Metadata);
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        Assert.Equal(["00:00:01", "00:00:02"], fixture.ViewModel.Markers.Select(marker => marker.TimeText));
        Assert.Equal([1.0, 2.0], fixture.ViewModel.MarkerPositionsSeconds);

        fixture.ViewModel.SeekMarkerCommand.Execute(fixture.ViewModel.Markers[1]);
        Assert.Equal(TimeSpan.FromSeconds(2), fixture.Playback.LastSeek);

        var first = fixture.ViewModel.Markers[0];
        first.Label = "Greeting";
        await fixture.ViewModel.CommitMarkerLabelCommand.ExecuteAsync(first);
        var path = Path.Combine(recording.DirectoryPath, "recording.json");
        var saved = await fixture.Storage.TryLoadMetadataAsync(path);
        Assert.Equal([new RecordingMarker(1_000, "Greeting"), new RecordingMarker(2_000, "Setup")], saved!.Markers);

        await fixture.ViewModel.DeleteMarkerCommand.ExecuteAsync(fixture.ViewModel.Markers[1]);
        saved = await fixture.Storage.TryLoadMetadataAsync(path);
        Assert.Equal([new RecordingMarker(1_000, "Greeting")], saved!.Markers);
        Assert.Single(fixture.ViewModel.Markers);
    }
}

public sealed class MarkerExportTests
{
    private static Transcript CreateTranscript() => new()
    {
        RecordingId = "recording",
        GeneratedAt = new DateTimeOffset(2026, 9, 9, 12, 0, 0, TimeSpan.Zero),
        Model = TranscriptionModel.SmallEn,
        Language = "en",
        DurationMs = 10_000,
        Segments =
        [
            new TranscriptSegment
            {
                Id = "one",
                Source = TranscriptSource.You,
                Start = TimeSpan.FromSeconds(1),
                End = TimeSpan.FromSeconds(2),
                OriginalText = "Hello",
                Text = "Hello",
            },
        ],
    };

    private static readonly RecordingMarker[] Markers = [new RecordingMarker(65_000, "Decision"), new RecordingMarker(3_723_000)];

    [Fact]
    public void Markdown_HasAMarkersSection()
    {
        var transcript = CreateTranscript();

        var markdown = new TranscriptExporter().Format(transcript, TranscriptExportFormat.Markdown, "Demo", transcript.GeneratedAt, Markers);

        Assert.Contains("## Markers", markdown, StringComparison.Ordinal);
        Assert.Contains("- [00:01:05] Decision", markdown, StringComparison.Ordinal);
        Assert.Contains("- [01:02:03]", markdown, StringComparison.Ordinal);
        Assert.True(markdown.IndexOf("## Markers", StringComparison.Ordinal) < markdown.IndexOf("## Transcript", StringComparison.Ordinal));
    }

    [Fact]
    public void Json_HasAMarkersArray()
    {
        var transcript = CreateTranscript();

        var json = JsonNode.Parse(new TranscriptExporter().Format(transcript, TranscriptExportFormat.Json, "Demo", transcript.GeneratedAt, Markers))!.AsObject();

        var markers = json["markers"]!.AsArray();
        Assert.Equal(2, markers.Count);
        Assert.Equal(65_000, (long)markers[0]!["offsetMs"]!);
        Assert.Equal("Decision", (string?)markers[0]!["label"]);
        Assert.NotNull(json["segments"]);
    }

    [Fact]
    public void WithoutMarkers_AndForTextSrtVtt_OutputIsUnchanged()
    {
        var transcript = CreateTranscript();
        var exporter = new TranscriptExporter();

        foreach (var format in new[] { TranscriptExportFormat.Text, TranscriptExportFormat.Srt, TranscriptExportFormat.Vtt })
        {
            Assert.Equal(
                exporter.Format(transcript, format, "Demo", transcript.GeneratedAt),
                exporter.Format(transcript, format, "Demo", transcript.GeneratedAt, Markers));
        }

        Assert.DoesNotContain("## Markers", exporter.Format(transcript, TranscriptExportFormat.Markdown, "Demo", transcript.GeneratedAt, []), StringComparison.Ordinal);
        Assert.DoesNotContain("\"markers\"", exporter.Format(transcript, TranscriptExportFormat.Json, "Demo", transcript.GeneratedAt), StringComparison.Ordinal);
    }
}
