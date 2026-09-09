using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;

namespace WhisperDesk.Tests;

public sealed class RecordingLibraryQueryTests
{
    [Fact]
    public void Apply_FiltersByNameCaseInsensitively()
    {
        var recordings = new[]
        {
            CreateItem("Weekly Standup", DateTimeOffset.Now),
            CreateItem("Sprint Planning", DateTimeOffset.Now.AddMinutes(-1)),
            CreateItem("standup notes", DateTimeOffset.Now.AddMinutes(-2)),
        };

        var result = RecordingLibraryQuery.Apply(recordings, "STANDUP", RecordingSortOrder.Newest);

        Assert.Equal(2, result.Count);
        Assert.All(result, item => Assert.Contains("standup", item.DisplayName, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Apply_WhitespaceOrNullSearch_ReturnsAllRecordings(string? search)
    {
        var recordings = new[]
        {
            CreateItem("A", DateTimeOffset.Now),
            CreateItem("B", DateTimeOffset.Now.AddMinutes(-1)),
        };

        var result = RecordingLibraryQuery.Apply(recordings, search, RecordingSortOrder.Newest);

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void Apply_NewestFirst_OrdersDescendingByCreatedAt()
    {
        var older = CreateItem("Older", DateTimeOffset.Now.AddHours(-2));
        var newer = CreateItem("Newer", DateTimeOffset.Now);

        var result = RecordingLibraryQuery.Apply([older, newer], null, RecordingSortOrder.Newest);

        Assert.Equal(newer, result[0]);
        Assert.Equal(older, result[1]);
    }

    [Fact]
    public void Apply_OldestFirst_OrdersAscendingByCreatedAt()
    {
        var older = CreateItem("Older", DateTimeOffset.Now.AddHours(-2));
        var newer = CreateItem("Newer", DateTimeOffset.Now);

        var result = RecordingLibraryQuery.Apply([newer, older], null, RecordingSortOrder.Oldest);

        Assert.Equal(older, result[0]);
        Assert.Equal(newer, result[1]);
    }

    private static RecordingCatalogItem CreateItem(string name, DateTimeOffset createdAt) => new(
        $"C:\\recordings\\{name}",
        new RecordingMetadata
        {
            Id = Guid.NewGuid().ToString("N"),
            CreatedAt = createdAt,
            Name = name,
            State = RecordingState.Completed,
            Microphone = new MicrophoneMetadata { Enabled = true },
            ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
        });
}
