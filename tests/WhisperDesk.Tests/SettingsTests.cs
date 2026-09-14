using WhisperDesk.Core.Models;
using WhisperDesk.Core.Settings;
using WhisperDesk.Core.Storage;
using WhisperDesk.Update;

namespace WhisperDesk.Tests;

public sealed class SettingsTests
{
    [Fact]
    public async Task Settings_SaveAndLoad()
    {
        using var temporary = new TemporaryDirectory();
        var store = new JsonSettingsStore(new AppDataPaths(temporary.Path));
        var expected = new ApplicationSettings
        {
            SelectedMicrophoneDeviceId = "mic-123",
            SelectedMicrophoneFriendlyName = "USB microphone",
            ComputerAudioMode = ComputerAudioMode.System,
            SelectedOutputDeviceId = "render-456",
            RememberedProcessName = "chrome",
            WindowWidth = 1200,
            WindowHeight = 800,
        };

        await store.SaveAsync(expected);
        var actual = await store.LoadAsync();

        Assert.Equal(expected.SelectedMicrophoneDeviceId, actual.SelectedMicrophoneDeviceId);
        Assert.Equal(expected.ComputerAudioMode, actual.ComputerAudioMode);
        Assert.Equal(expected.SelectedOutputDeviceId, actual.SelectedOutputDeviceId);
        Assert.Equal(expected.RememberedProcessName, actual.RememberedProcessName);
        Assert.Equal(expected.WindowWidth, actual.WindowWidth);
    }

    [Fact]
    public async Task Settings_NewCheckpoint3Fields_RoundTrip()
    {
        using var temporary = new TemporaryDirectory();
        var store = new JsonSettingsStore(new AppDataPaths(temporary.Path));

        await store.SaveAsync(new ApplicationSettings
        {
            DefaultExportFormat = "Markdown",
            RecoverInterruptedRecordingsOnStartup = false,
            IncludePrereleaseUpdates = true,
            CheckForUpdatesOnStartup = true,
        });
        var actual = await store.LoadAsync();

        Assert.Equal("Markdown", actual.DefaultExportFormat);
        Assert.False(actual.RecoverInterruptedRecordingsOnStartup);
        Assert.True(actual.IncludePrereleaseUpdates);
        Assert.True(actual.CheckForUpdatesOnStartup);
    }

    [Fact]
    public async Task Settings_MissingCheckpoint3Fields_FallBackToDefaults()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        paths.EnsureCreated();
        await File.WriteAllTextAsync(paths.SettingsFile, "{\"selectedMicrophoneDeviceId\":\"mic-1\"}");

        var actual = await new JsonSettingsStore(paths).LoadAsync();

        Assert.Equal("Text", actual.DefaultExportFormat);
        Assert.True(actual.RecoverInterruptedRecordingsOnStartup);
        Assert.Equal("Auto", actual.ComputeBackend);
        Assert.Equal(0, actual.GpuDeviceIndex);
        Assert.Equal(0, actual.TranscriptionThreadCount);
        Assert.False(actual.UseFlashAttention);
        Assert.False(actual.IncludePrereleaseUpdates);
        Assert.False(actual.CheckForUpdatesOnStartup);
    }

    [Fact]
    public async Task Settings_SpeakerIdentificationFields_RoundTrip()
    {
        using var temporary = new TemporaryDirectory();
        var store = new JsonSettingsStore(new AppDataPaths(temporary.Path));

        await store.SaveAsync(new ApplicationSettings
        {
            IdentifySpeakers = false,
            ExpectedSpeakerCount = 3,
            SpeakerMatchThreshold = 0.45,
            TranscriptViewMode = "Segments",
            TranscriptFontSize = 20,
            ShowTranscriptTimestamps = false,
        });
        var actual = await store.LoadAsync();

        Assert.False(actual.IdentifySpeakers);
        Assert.Equal(3, actual.ExpectedSpeakerCount);
        Assert.Equal(0.45, actual.SpeakerMatchThreshold);
        Assert.Equal("Segments", actual.TranscriptViewMode);
        Assert.Equal(20, actual.TranscriptFontSize);
        Assert.False(actual.ShowTranscriptTimestamps);
    }

    [Fact]
    public async Task Settings_MissingSpeakerIdentificationFields_FallBackToDefaults()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        paths.EnsureCreated();
        await File.WriteAllTextAsync(paths.SettingsFile, "{\"selectedMicrophoneDeviceId\":\"mic-1\"}");

        var actual = await new JsonSettingsStore(paths).LoadAsync();

        Assert.True(actual.IdentifySpeakers);
        Assert.Equal(0, actual.ExpectedSpeakerCount);
        Assert.Equal(0.8, actual.SpeakerMatchThreshold);
        Assert.Equal("Speakers", actual.TranscriptViewMode);
        Assert.Equal(15, actual.TranscriptFontSize);
        Assert.True(actual.ShowTranscriptTimestamps);
    }

    [Fact]
    public async Task SettingsFile_NeverContainsUpdateCredential()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        await new DpapiUpdateCredentialStore(paths).SaveAsync("settings-must-not-leak-this-token");
        await new JsonSettingsStore(paths).SaveAsync(new ApplicationSettings { IncludePrereleaseUpdates = true });

        var json = await File.ReadAllTextAsync(paths.SettingsFile);

        Assert.DoesNotContain("settings-must-not-leak-this-token", json, StringComparison.Ordinal);
        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InvalidStoredEnum_ReturnsSafeDefaults()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        paths.EnsureCreated();
        await File.WriteAllTextAsync(paths.SettingsFile, "{\"computerAudioMode\":\"not-a-mode\"}");

        var actual = await new JsonSettingsStore(paths).LoadAsync();

        Assert.Equal(ComputerAudioMode.None, actual.ComputerAudioMode);
        Assert.Null(actual.SelectedMicrophoneDeviceId);
    }

    [Fact]
    public void MissingRememberedMicrophone_IsShownAsUnavailableWithoutSubstitution()
    {
        AudioDeviceInfo[] devices = [AudioDeviceInfo.None, new("available", "Built-in mic")];

        var result = DeviceSelectionResolver.ResolveMicrophone(devices, "missing-id", "USB mic");

        Assert.Equal("missing-id", result.Selection.Id);
        Assert.False(result.Selection.IsAvailable);
        Assert.Contains("unavailable", result.Notice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingOutput_UsesVisibleFallbackAndReportsChange()
    {
        AudioDeviceInfo[] devices = [new("new-default", "Speakers")];

        var result = DeviceSelectionResolver.ResolveOutput(devices, "gone", "Old headset");

        Assert.Equal("new-default", result.Selection.Id);
        Assert.Contains("Using Speakers", result.Notice, StringComparison.Ordinal);
    }
}
