using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using WhisperDesk.App.Services;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Settings;
using WhisperDesk.Core.Storage;
using WhisperDesk.Update;

namespace WhisperDesk.Tests;

public sealed class AnonymousUpdateTests
{
    [Fact]
    public async Task Check_WithoutToken_SendsNoAuthorizationHeader()
    {
        using var fixture = new Fixture();
        fixture.Handler.Enqueue(HttpStatusCode.OK, "[]");

        await fixture.Service.CheckAsync(null, includePrereleases: true);

        Assert.Null(Assert.Single(fixture.Handler.Requests).Headers.Authorization);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Check_WithBlankToken_SendsNoAuthorizationHeader(string token)
    {
        using var fixture = new Fixture();
        fixture.Handler.Enqueue(HttpStatusCode.OK, "[]");

        await fixture.Service.CheckAsync(token, includePrereleases: true);

        Assert.Null(Assert.Single(fixture.Handler.Requests).Headers.Authorization);
    }

    [Fact]
    public async Task Check_WithSavedToken_StillSendsIt()
    {
        using var fixture = new Fixture();
        fixture.Handler.Enqueue(HttpStatusCode.OK, "[]");

        await fixture.Service.CheckAsync(" saved-token ", includePrereleases: true);

        var header = Assert.Single(fixture.Handler.Requests).Headers.Authorization;
        Assert.Equal("Bearer", header?.Scheme);
        Assert.Equal("saved-token", header?.Parameter);
    }

    [Fact]
    public async Task Download_WithoutToken_SendsNoAuthorizationHeaderAndStillVerifiesSha256()
    {
        using var fixture = new Fixture();
        var payload = Encoding.UTF8.GetBytes("anonymous installer");
        var hash = Convert.ToHexStringLower(SHA256.HashData(payload));
        fixture.Handler.Enqueue(HttpStatusCode.OK, $"{hash}  WhisperDesk-Setup-0.2.0-beta.1.exe\n", "text/plain");
        fixture.Handler.EnqueueBytes(payload);

        var installer = await fixture.Service.DownloadAsync(Release(), null);

        Assert.Equal(hash, installer.ExpectedSha256);
        Assert.Equal(2, fixture.Handler.Requests.Count);
        Assert.All(fixture.Handler.Requests, request => Assert.Null(request.Headers.Authorization));
    }

    [Fact]
    public async Task Download_WithoutToken_StillRejectsAHashMismatch()
    {
        using var fixture = new Fixture();
        fixture.Handler.Enqueue(HttpStatusCode.OK, $"{new string('b', 64)}  WhisperDesk-Setup-0.2.0-beta.1.exe\n", "text/plain");
        fixture.Handler.EnqueueBytes(Encoding.UTF8.GetBytes("tampered"));

        await Assert.ThrowsAsync<InvalidDataException>(() => fixture.Service.DownloadAsync(Release(), null));
    }

    [Fact]
    public async Task Check_RateLimitedWithoutToken_SaysTheHourlyLimitWasHit()
    {
        using var fixture = new Fixture();
        fixture.Handler.Enqueue(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{}") };
            response.Headers.Add("X-RateLimit-Remaining", "0");
            return response;
        });

        var exception = await Assert.ThrowsAsync<UpdateRateLimitException>(
            () => fixture.Service.CheckAsync(null, includePrereleases: true));

        Assert.Contains("hourly limit", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Check_RejectedWithoutToken_NeverAsksForATokenOrMentionsAPrivateRepository(HttpStatusCode status)
    {
        using var fixture = new Fixture();
        fixture.Handler.Enqueue(status, "{}");

        var exception = await Assert.ThrowsAsync<UpdateAuthenticationException>(
            () => fixture.Service.CheckAsync(null, includePrereleases: true));

        Assert.DoesNotContain("private", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("save a", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Check_RejectedWithToken_MentionsTheSavedTokenButNotAPrivateRepository()
    {
        using var fixture = new Fixture();
        fixture.Handler.Enqueue(HttpStatusCode.Unauthorized, "{}");

        var exception = await Assert.ThrowsAsync<UpdateAuthenticationException>(
            () => fixture.Service.CheckAsync("bad-secret", includePrereleases: true));

        Assert.Contains("token", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bad-secret", exception.Message, StringComparison.Ordinal);
    }

    private static UpdateRelease Release() => new(
        "v0.2.0-beta.1",
        SemanticVersion.Parse("0.2.0-beta.1"),
        true,
        new Uri("https://api.github.com/repos/Jeffgarrett37/WhisperDesk/releases/assets/10"),
        new Uri("https://api.github.com/repos/Jeffgarrett37/WhisperDesk/releases/assets/11"));

    private sealed class Fixture : IDisposable
    {
        private readonly TemporaryDirectory temporary = new();
        private readonly HttpClient httpClient;

        public Fixture()
        {
            Handler = new StubHttpMessageHandler();
            httpClient = new HttpClient(Handler);
            Service = new GitHubUpdateService(httpClient, new AppDataPaths(temporary.Path), AppVersionInfo.FromString("0.1.0"));
        }

        public StubHttpMessageHandler Handler { get; }

        public GitHubUpdateService Service { get; }

        public void Dispose()
        {
            httpClient.Dispose();
            temporary.Dispose();
        }
    }
}

public sealed class AnonymousUpdateViewModelTests
{
    [Fact]
    public async Task CheckForUpdates_RunsWithNoSavedToken()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();

        await fixture.ViewModel.CheckForUpdatesCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.UpdateService.CheckCalls);
        Assert.Null(fixture.UpdateService.LastToken);
        Assert.False(fixture.ViewModel.HasSavedUpdateToken);
        Assert.Equal("Up to date.", fixture.ViewModel.UpdateStatusText);
    }

    [Fact]
    public async Task StartupCheck_RunsWithoutATokenWhenEnabled()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        fixture.SettingsStore.Current.CheckForUpdatesOnStartup = true;

        await fixture.ViewModel.InitializeAsync();
        await WaitForAsync(() => fixture.UpdateService.CheckCalls == 1);

        Assert.Null(fixture.UpdateService.LastToken);
    }

    [Fact]
    public async Task Settings_NoLongerAskForATokenOrMentionAPrivateRepository()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();

        Assert.DoesNotContain("private", fixture.ViewModel.UpdateStatusText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private", SettingsText.Description(SettingsSection.Updates), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }
}

public sealed class GlobalHotkeySettingsTests
{
    [Fact]
    public async Task DefaultsAreCtrlAltRAndCtrlAltM_AndAreRegisteredAtStartup()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();

        await fixture.ViewModel.InitializeAsync();

        Assert.Equal("Ctrl+Alt+R", fixture.Hotkeys.GestureFor(HotkeyAction.ToggleRecording)?.Format());
        Assert.Equal("Ctrl+Alt+M", fixture.Hotkeys.GestureFor(HotkeyAction.AddMarker)?.Format());
        Assert.Equal(HotkeyStatus.Active, fixture.ViewModel.RecordHotkey.Status);
        Assert.Equal(HotkeyStatus.Active, fixture.ViewModel.MarkerHotkey.Status);
    }

    [Fact]
    public async Task ChangingAndDisablingAHotkey_ReconfiguresItImmediately_AndPersistsOnCloseSettings()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.CaptureHotkey(
            fixture.ViewModel.RecordHotkey,
            (int)(HotkeyModifiers.Control | HotkeyModifiers.Shift),
            0x57);
        fixture.ViewModel.MarkerHotkey.IsEnabled = false;
        await fixture.ViewModel.CloseSettingsCommand.ExecuteAsync(null);

        Assert.Equal("Ctrl+Shift+W", fixture.Hotkeys.GestureFor(HotkeyAction.ToggleRecording)?.Format());
        Assert.Null(fixture.Hotkeys.GestureFor(HotkeyAction.AddMarker));
        Assert.Equal(HotkeyStatus.Off, fixture.ViewModel.MarkerHotkey.Status);
        var saved = await fixture.SettingsStore.LoadAsync();
        Assert.Equal("Ctrl+Shift+W", saved.HotkeyRecordGesture);
        Assert.True(saved.HotkeyRecordEnabled);
        Assert.Equal("Ctrl+Alt+M", saved.HotkeyMarkerGesture);
        Assert.False(saved.HotkeyMarkerEnabled);

        // A restart (a second view model on the same settings) restores both.
        var restartedHotkeys = new FakeGlobalHotkeyService();
        using var restarted = fixture.CreateAdditionalViewModel(restartedHotkeys);
        await restarted.InitializeAsync();
        Assert.Equal("Ctrl+Shift+W", restartedHotkeys.GestureFor(HotkeyAction.ToggleRecording)?.Format());
        Assert.Null(restartedHotkeys.GestureFor(HotkeyAction.AddMarker));
        Assert.False(restarted.MarkerHotkey.IsEnabled);
    }

    [Fact]
    public async Task AKeyAnotherAppOwns_ShowsAsUnavailable()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        fixture.Hotkeys.UnavailableGestures.Add("Ctrl+Alt+R");

        await fixture.ViewModel.InitializeAsync();

        Assert.Equal(HotkeyStatus.Unavailable, fixture.ViewModel.RecordHotkey.Status);
        Assert.True(fixture.ViewModel.RecordHotkey.IsUnavailable);
        Assert.Contains("Unavailable", fixture.ViewModel.RecordHotkey.StatusText, StringComparison.Ordinal);
        Assert.Equal(HotkeyStatus.Active, fixture.ViewModel.MarkerHotkey.Status);
    }

    [Fact]
    public async Task InvalidSavedGesture_FallsBackToTheDefault()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        fixture.SettingsStore.Current.HotkeyRecordGesture = "nonsense";

        await fixture.ViewModel.InitializeAsync();

        Assert.Equal("Ctrl+Alt+R", fixture.ViewModel.RecordHotkey.GestureText);
    }

    [Fact]
    public async Task CapturingAnUnsafeOrDuplicateCombination_IsRefusedWithAMessage()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.CaptureHotkey(fixture.ViewModel.RecordHotkey, (int)HotkeyModifiers.Shift, 0x52);
        Assert.Equal("Ctrl+Alt+R", fixture.ViewModel.RecordHotkey.GestureText);
        Assert.NotEmpty(fixture.ViewModel.HotkeyMessage);

        fixture.ViewModel.CaptureHotkey(
            fixture.ViewModel.RecordHotkey,
            (int)(HotkeyModifiers.Control | HotkeyModifiers.Alt),
            0x4D);
        Assert.Equal("Ctrl+Alt+R", fixture.ViewModel.RecordHotkey.GestureText);
        Assert.Contains("already used", fixture.ViewModel.HotkeyMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResetHotkey_RestoresTheDefaultCombination()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.CaptureHotkey(fixture.ViewModel.RecordHotkey, (int)HotkeyModifiers.Control | (int)HotkeyModifiers.Alt, 0x57);

        fixture.ViewModel.ResetHotkeyCommand.Execute(fixture.ViewModel.RecordHotkey);

        Assert.Equal("Ctrl+Alt+R", fixture.ViewModel.RecordHotkey.GestureText);
        Assert.Equal("Ctrl+Alt+R", fixture.Hotkeys.GestureFor(HotkeyAction.ToggleRecording)?.Format());
    }

    [Fact]
    public async Task Settings_RoundTripHotkeyFieldsThroughTheJsonStore()
    {
        using var temporary = new TemporaryDirectory();
        var store = new JsonSettingsStore(new AppDataPaths(temporary.Path));

        await store.SaveAsync(new ApplicationSettings
        {
            HotkeyRecordGesture = "Ctrl+Shift+F9",
            HotkeyRecordEnabled = false,
            HotkeyMarkerGesture = "Alt+Win+K",
        });
        var actual = await store.LoadAsync();

        Assert.Equal("Ctrl+Shift+F9", actual.HotkeyRecordGesture);
        Assert.False(actual.HotkeyRecordEnabled);
        Assert.Equal("Alt+Win+K", actual.HotkeyMarkerGesture);
        Assert.True(actual.HotkeyMarkerEnabled);
        Assert.Equal("Ctrl+Alt+R", new ApplicationSettings().HotkeyRecordGesture);
        Assert.Equal("Ctrl+Alt+M", new ApplicationSettings().HotkeyMarkerGesture);
    }
}

public sealed class ToggleRecordingTests
{
    private static readonly AudioDeviceInfo Mic = new("mic-1", "Mic");

    [Fact]
    public async Task Toggle_StartsThenStopsRecording_WithoutRequestingTheWindow()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        var windowRequests = 0;
        fixture.ViewModel.ShowWindowRequested += (_, _) => windowRequests++;
        fixture.ViewModel.SelectedMicrophone = Mic;
        Assert.Equal("Start recording", fixture.ViewModel.ToggleRecordingLabel);
        Assert.True(fixture.ViewModel.CanToggleRecording);

        await fixture.ViewModel.ToggleRecordingCommand.ExecuteAsync(null);

        Assert.Equal(RecordingState.Recording, fixture.ViewModel.CurrentState);
        Assert.Equal("Stop recording", fixture.ViewModel.ToggleRecordingLabel);
        Assert.True(fixture.ViewModel.CanToggleRecording);

        await fixture.ViewModel.ToggleRecordingCommand.ExecuteAsync(null);

        Assert.Equal(RecordingState.Completed, fixture.ViewModel.CurrentState);
        Assert.Equal(0, windowRequests);
    }

    [Fact]
    public async Task HotkeyPress_TogglesRecording_AndMarkerPressIsHarmless()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.SelectedMicrophone = Mic;

        fixture.Hotkeys.Press(HotkeyAction.ToggleRecording);
        await WaitForAsync(() => fixture.ViewModel.CurrentState == RecordingState.Recording);

        fixture.Hotkeys.Press(HotkeyAction.AddMarker);
        Assert.Equal(RecordingState.Recording, fixture.ViewModel.CurrentState);

        fixture.Hotkeys.Press(HotkeyAction.ToggleRecording);
        await WaitForAsync(() => fixture.ViewModel.CurrentState == RecordingState.Completed);
    }

    [Fact]
    public async Task Toggle_WithNoUsableSource_DoesNothingAndIsDisabled()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        var windowRequests = 0;
        fixture.ViewModel.ShowWindowRequested += (_, _) => windowRequests++;

        await fixture.ViewModel.ToggleRecordingCommand.ExecuteAsync(null);

        Assert.False(fixture.ViewModel.CanToggleRecording);
        Assert.Equal(RecordingState.Idle, fixture.ViewModel.CurrentState);
        Assert.Equal(0, windowRequests);
    }

    [Fact]
    public async Task Toggle_WhileATranscriptionRuns_ShowsTheWindowInsteadOfRecording()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        var windowRequests = 0;
        fixture.ViewModel.ShowWindowRequested += (_, _) => windowRequests++;
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.Transcription.IsTranscribing = true;

        Assert.False(fixture.ViewModel.CanRecord);
        Assert.True(fixture.ViewModel.CanToggleRecording);
        await fixture.ViewModel.ToggleRecordingCommand.ExecuteAsync(null);

        Assert.Equal(1, windowRequests);
        Assert.Equal(RecordingState.Idle, fixture.ViewModel.CurrentState);
        fixture.ViewModel.Transcription.IsTranscribing = false;
    }

    [Fact]
    public async Task Toggle_FromSettings_ClosesThemAndStartsRecording()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        fixture.ViewModel.SelectedMicrophone = Mic;
        fixture.ViewModel.IsSettingsVisible = true;
        Assert.False(fixture.ViewModel.CanRecord);

        await fixture.ViewModel.ToggleRecordingCommand.ExecuteAsync(null);

        Assert.False(fixture.ViewModel.IsSettingsVisible);
        Assert.Equal(RecordingState.Recording, fixture.ViewModel.CurrentState);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 300 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }
}
