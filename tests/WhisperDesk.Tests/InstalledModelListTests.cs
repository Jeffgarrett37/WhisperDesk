using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.App.Services;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;

namespace WhisperDesk.Tests;

/// <summary>The per-recording card lists only downloaded models; Settings keeps listing all of them.</summary>
public sealed class InstalledModelListTests
{
    [Fact]
    public async Task InstalledModels_ListsOnlyDownloadedModels_WhileModelsListsAll()
    {
        using var fixture = Fixture.Create(TranscriptionModel.SmallEn);

        await fixture.ViewModel.LoadRecordingAsync(null, TranscriptionModel.SmallEn, "auto");

        Assert.Equal(2, fixture.ViewModel.Models.Count);
        var installed = Assert.Single(fixture.ViewModel.InstalledModels);
        Assert.Equal(TranscriptionModel.SmallEn, installed.Model);
        Assert.True(fixture.ViewModel.HasInstalledModels);
        Assert.False(fixture.ViewModel.HasNoInstalledModels);
        Assert.Same(installed, fixture.ViewModel.CardModel);
    }

    [Fact]
    public async Task InstalledModels_UpdateAfterADownloadAndAfterADelete()
    {
        using var fixture = Fixture.Create(TranscriptionModel.SmallEn);
        await fixture.ViewModel.LoadRecordingAsync(null, TranscriptionModel.SmallEn, "auto");
        var tiny = fixture.ViewModel.Models.Single(model => model.Model == TranscriptionModel.TinyEn);

        await fixture.ViewModel.DownloadModelRowCommand.ExecuteAsync(tiny);

        Assert.Equal(2, fixture.ViewModel.InstalledModels.Count);
        Assert.Contains(fixture.ViewModel.InstalledModels, model => model.Model == TranscriptionModel.TinyEn);

        var small = fixture.ViewModel.Models.Single(model => model.Model == TranscriptionModel.SmallEn);
        await fixture.ViewModel.DeleteModelRowCommand.ExecuteAsync(small);

        var remaining = Assert.Single(fixture.ViewModel.InstalledModels);
        Assert.Equal(TranscriptionModel.TinyEn, remaining.Model);
        Assert.Equal(2, fixture.ViewModel.Models.Count);
    }

    [Fact]
    public async Task EnsureInstalledSelection_PicksTheFirstInstalledModelWhenTheDefaultIsMissing()
    {
        using var fixture = Fixture.Create(TranscriptionModel.SmallEn);

        // The saved default (Tiny) is not downloaded, so the card falls back to the installed Small.
        await fixture.ViewModel.LoadRecordingAsync(null, TranscriptionModel.TinyEn, "auto");
        fixture.ViewModel.EnsureInstalledSelection();

        Assert.Equal(TranscriptionModel.SmallEn, fixture.ViewModel.SelectedModel?.Model);
        Assert.Equal(TranscriptionModel.SmallEn, fixture.ViewModel.CardModel?.Model);
        // The fallback is not remembered as the owner's chosen default.
        Assert.Equal(TranscriptionModel.TinyEn, fixture.ViewModel.DefaultModel);
    }

    [Fact]
    public async Task EnsureInstalledSelection_PrefersTheConfiguredDefaultWhenItIsInstalled()
    {
        using var fixture = Fixture.Create(TranscriptionModel.TinyEn, TranscriptionModel.SmallEn);

        await fixture.ViewModel.LoadRecordingAsync(null, TranscriptionModel.SmallEn, "auto");
        fixture.ViewModel.EnsureInstalledSelection();

        Assert.Equal(TranscriptionModel.SmallEn, fixture.ViewModel.SelectedModel?.Model);
    }

    [Fact]
    public async Task SettingsKeepsAnUninstalledDefaultSelected_UntilEnsureInstalledSelectionRuns()
    {
        using var fixture = Fixture.Create(TranscriptionModel.SmallEn);
        await fixture.ViewModel.LoadRecordingAsync(null, TranscriptionModel.SmallEn, "auto");

        // The owner picks a model they have not downloaded as the default, in Settings.
        fixture.ViewModel.SelectedModel = fixture.ViewModel.Models.Single(model => model.Model == TranscriptionModel.TinyEn);
        fixture.ViewModel.RefreshModelsForSettings();

        Assert.Equal(TranscriptionModel.TinyEn, fixture.ViewModel.SelectedModel?.Model);
        Assert.False(fixture.ViewModel.CanTranscribe);
        Assert.Null(fixture.ViewModel.CardModel);

        // Leaving Settings gives the card a usable model without forgetting the chosen default.
        fixture.ViewModel.EnsureInstalledSelection();

        Assert.Equal(TranscriptionModel.SmallEn, fixture.ViewModel.SelectedModel?.Model);
        Assert.Equal(TranscriptionModel.TinyEn, fixture.ViewModel.DefaultModel);
    }

    [Fact]
    public async Task CardModelSetter_IgnoresNullAndSelectsAChosenInstalledModel()
    {
        using var fixture = Fixture.Create(TranscriptionModel.TinyEn, TranscriptionModel.SmallEn);
        await fixture.ViewModel.LoadRecordingAsync(null, TranscriptionModel.SmallEn, "auto");

        fixture.ViewModel.CardModel = null;
        Assert.Equal(TranscriptionModel.SmallEn, fixture.ViewModel.SelectedModel?.Model);

        fixture.ViewModel.CardModel = fixture.ViewModel.InstalledModels.Single(model => model.Model == TranscriptionModel.TinyEn);
        Assert.Equal(TranscriptionModel.TinyEn, fixture.ViewModel.SelectedModel?.Model);
        Assert.Equal(TranscriptionModel.TinyEn, fixture.ViewModel.DefaultModel);
    }

    [Fact]
    public async Task NoModelInstalled_HasNoCardList()
    {
        using var fixture = Fixture.Create();

        await fixture.ViewModel.LoadRecordingAsync(null, TranscriptionModel.SmallEn, "auto");

        Assert.Empty(fixture.ViewModel.InstalledModels);
        Assert.False(fixture.ViewModel.HasInstalledModels);
        Assert.True(fixture.ViewModel.HasNoInstalledModels);
        Assert.Null(fixture.ViewModel.CardModel);
        Assert.Equal(2, fixture.ViewModel.Models.Count);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TemporaryDirectory temporary;

        private Fixture(TemporaryDirectory temporary, TranscriptionViewModel viewModel)
        {
            this.temporary = temporary;
            ViewModel = viewModel;
        }

        public TranscriptionViewModel ViewModel { get; }

        public static Fixture Create(params TranscriptionModel[] installed)
        {
            var temporary = new TemporaryDirectory();
            var models = new StubModelManager();
            models.SetInstalled(installed);
            var viewModel = new TranscriptionViewModel(
                models,
                new StubTranscriptionEngine(),
                new TranscriptRepository(),
                new TranscriptExporter(),
                new FakePlaybackService(),
                new FakeDesktopDialogService(),
                new FakeClipboardService(),
                new WhisperAccelerationManager(new AppDataPaths(temporary.Path)),
                new StubSpeakerModelManager(),
                new StubSpeechModelManager(),
                new StubSpeakerReidentifier(),
                NullLogger<TranscriptionViewModel>.Instance);
            return new Fixture(temporary, viewModel);
        }

        public void Dispose()
        {
            ViewModel.Dispose();
            temporary.Dispose();
        }
    }
}
