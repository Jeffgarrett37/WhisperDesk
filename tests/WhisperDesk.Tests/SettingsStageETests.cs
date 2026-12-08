using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.App.Converters;
using WhisperDesk.App.Services;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Speakers;
using WhisperDesk.Transcription.Speech;

namespace WhisperDesk.Tests;

/// <summary>Stage E (docs/redesign-mock-fidelity-plan.md): Settings → Models per-row download state, and the Settings wording.</summary>
public sealed class SettingsStageETests
{
    private static TranscriptionViewModel CreateViewModel(
        TemporaryDirectory temporary,
        IModelManager models,
        ISpeakerModelManager? speakerModels = null,
        ISpeechModelManager? speechModels = null) =>
        new(
            models,
            new StubTranscriptionEngine(),
            new TranscriptRepository(),
            new TranscriptExporter(),
            new FakePlaybackService(),
            new FakeDesktopDialogService(),
            new FakeClipboardService(),
            new WhisperAccelerationManager(new AppDataPaths(temporary.Path)),
            speakerModels ?? new StubSpeakerModelManager(),
            speechModels ?? new StubSpeechModelManager(),
            new StubSpeakerReidentifier(),
            NullLogger<TranscriptionViewModel>.Instance);

    private static async Task WaitForAsync(Func<bool> condition)
    {
        // Progress<T> posts to the thread pool when there is no synchronization context, so give it a moment.
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "the expected state was never reached");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task RowDownload_MirrorsProgressOnThatRowOnly_AndCancelStopsIt()
    {
        using var temporary = new TemporaryDirectory();
        var models = new ProgressingModelManager();
        var viewModel = CreateViewModel(temporary, models);
        await viewModel.LoadRecordingAsync(null, TranscriptionModel.SmallEn, "auto");
        var turbo = viewModel.Models.Single(row => row.Model == TranscriptionModel.LargeV3Turbo);
        Assert.True(turbo.CanDownload);
        Assert.False(turbo.CancelDownloadCommand.CanExecute(null));

        var download = viewModel.DownloadModelRowCommand.ExecuteAsync(turbo);
        await models.Started;
        await WaitForAsync(() => turbo.IsDownloading && Math.Abs(turbo.DownloadProgress - 0.38) < 1e-9);

        Assert.False(turbo.CanDownload);
        Assert.True(turbo.CancelDownloadCommand.CanExecute(null));
        Assert.All(viewModel.Models.Where(row => row != turbo), row =>
        {
            Assert.False(row.IsDownloading);
            Assert.Equal(0, row.DownloadProgress);
        });
        Assert.False(viewModel.IsDownloadingSpeakerModels);
        Assert.False(viewModel.IsDownloadingSpeechModel);

        turbo.CancelDownloadCommand.Execute(null);
        await download;

        Assert.All(viewModel.Models, row => Assert.False(row.IsDownloading));
        Assert.False(viewModel.IsDownloading);
        Assert.Equal("Model download canceled.", viewModel.StatusMessage);
        Assert.False(viewModel.Models.Single(row => row.Model == TranscriptionModel.LargeV3Turbo).IsInstalled);
        viewModel.Dispose();
    }

    [Fact]
    public async Task RowDownload_Completes_InstallsTheModelAndClearsTheRowState()
    {
        using var temporary = new TemporaryDirectory();
        var models = new ProgressingModelManager();
        var viewModel = CreateViewModel(temporary, models);
        await viewModel.LoadRecordingAsync(null, TranscriptionModel.SmallEn, "auto");
        var medium = viewModel.Models.Single(row => row.Model == TranscriptionModel.MediumEnQ5_0);

        var download = viewModel.DownloadModelRowCommand.ExecuteAsync(medium);
        await models.Started;
        models.Release();
        await download;

        var refreshed = viewModel.Models.Single(row => row.Model == TranscriptionModel.MediumEnQ5_0);
        Assert.True(refreshed.IsInstalled);
        Assert.False(refreshed.IsDownloading);
        Assert.All(viewModel.Models, row => Assert.False(row.IsDownloading));
        viewModel.Dispose();
    }

    [Fact]
    public async Task RowDownload_StillShowsOnTheRebuiltRow_WhenTheModelListIsRefreshedMidDownload()
    {
        using var temporary = new TemporaryDirectory();
        var models = new ProgressingModelManager();
        var viewModel = CreateViewModel(temporary, models);
        await viewModel.LoadRecordingAsync(null, TranscriptionModel.SmallEn, "auto");
        var turbo = viewModel.Models.Single(row => row.Model == TranscriptionModel.LargeV3Turbo);

        var download = viewModel.DownloadModelRowCommand.ExecuteAsync(turbo);
        await models.Started;
        await WaitForAsync(() => turbo.IsDownloading);

        // Opening Settings rebuilds the rows from the model manager; the new objects must pick the download up.
        viewModel.RefreshModelsForSettings();
        var rebuilt = viewModel.Models.Single(row => row.Model == TranscriptionModel.LargeV3Turbo);
        Assert.NotSame(turbo, rebuilt);
        Assert.True(rebuilt.IsDownloading);
        Assert.True(rebuilt.CancelDownloadCommand.CanExecute(null));

        rebuilt.CancelDownloadCommand.Execute(null);
        await download;
        Assert.All(viewModel.Models, row => Assert.False(row.IsDownloading));
        viewModel.Dispose();
    }

    [Fact]
    public async Task RowButtons_AreDisabledOnlyWhileADownloadRuns_AndEnabledWhenIdle()
    {
        using var temporary = new TemporaryDirectory();
        var models = new ProgressingModelManager();
        var viewModel = CreateViewModel(temporary, models);
        await viewModel.LoadRecordingAsync(null, TranscriptionModel.SmallEn, "auto");
        var small = viewModel.Models.Single(row => row.Model == TranscriptionModel.SmallEn);
        var turbo = viewModel.Models.Single(row => row.Model == TranscriptionModel.LargeV3Turbo);

        // Idle: the XAML enables Remove / Download from !IsBusy.
        Assert.False(viewModel.IsBusy);

        var download = viewModel.DownloadModelRowCommand.ExecuteAsync(turbo);
        await models.Started;

        // One download at a time: busy now, so Remove is a no-op and the model stays installed.
        Assert.True(viewModel.IsBusy);
        await viewModel.DeleteModelRowCommand.ExecuteAsync(small);
        Assert.True(viewModel.Models.Single(row => row.Model == TranscriptionModel.SmallEn).IsInstalled);

        turbo.CancelDownloadCommand.Execute(null);
        await download;

        // Idle again: Remove works.
        Assert.False(viewModel.IsBusy);
        await viewModel.DeleteModelRowCommand.ExecuteAsync(
            viewModel.Models.Single(row => row.Model == TranscriptionModel.SmallEn));
        Assert.False(viewModel.Models.Single(row => row.Model == TranscriptionModel.SmallEn).IsInstalled);
        viewModel.Dispose();
    }

    [Fact]
    public async Task DefaultChip_FollowsTheSelectedModel()
    {
        using var temporary = new TemporaryDirectory();
        var viewModel = CreateViewModel(temporary, new ProgressingModelManager());
        await viewModel.LoadRecordingAsync(null, TranscriptionModel.SmallEn, "auto");

        Assert.Equal([TranscriptionModel.SmallEn], viewModel.Models.Where(row => row.IsDefault).Select(row => row.Model));

        viewModel.UseRecommendedModelCommand.Execute(null);

        Assert.Equal([TranscriptionModel.LargeV3Turbo], viewModel.Models.Where(row => row.IsDefault).Select(row => row.Model));
        Assert.Contains(viewModel.Models, row => row.IsRecommended && row.Model == TranscriptionModel.LargeV3Turbo);
        viewModel.Dispose();
    }

    [Fact]
    public async Task SilenceModelDownload_FlagsOnlyItsOwnRow_UntilItFinishes()
    {
        using var temporary = new TemporaryDirectory();
        var speech = new GatedDownloadSpeechModelManager();
        var viewModel = CreateViewModel(temporary, new StubModelManager(), speechModels: speech);
        Assert.Equal("864.4 KB", viewModel.SpeechModelSizeLabel);
        Assert.Equal("43.5 MB", viewModel.SpeakerModelsSizeLabel);

        var download = viewModel.DownloadSpeechModelCommand.ExecuteAsync(null);
        await speech.Started;

        Assert.True(viewModel.IsDownloadingSpeechModel);
        Assert.False(viewModel.IsDownloadingSpeakerModels);
        Assert.All(viewModel.Models, row => Assert.False(row.IsDownloading));

        speech.Release();
        await download;

        Assert.False(viewModel.IsDownloadingSpeechModel);
        Assert.True(viewModel.IsSpeechModelInstalled);
        viewModel.Dispose();
    }

    [Fact]
    public void EverySectionHasATitleADescriptionAndAFooterNote()
    {
        foreach (var section in Enum.GetValues<SettingsSection>())
        {
            Assert.False(string.IsNullOrWhiteSpace(SettingsText.Title(section)), $"{section} title");
            Assert.False(string.IsNullOrWhiteSpace(SettingsText.Description(section)), $"{section} description");
            Assert.False(string.IsNullOrWhiteSpace(SettingsText.FooterNote(section)), $"{section} footer");
        }

        Assert.Equal("Storage & diagnostics", SettingsText.Title(SettingsSection.Storage));
        Assert.Equal(
            @"Downloaded on demand into %LOCALAPPDATA%\WhisperDesk\Models. Nothing is bundled and nothing downloads on its own.",
            SettingsText.Description(SettingsSection.Models));
        Assert.Equal(
            "Downloads are explicit and cancellable; a partial file is never used.",
            SettingsText.FooterNote(SettingsSection.Models));
    }

    [Theory]
    [InlineData(ComputeBackend.Vulkan, 0, "Vulkan · device 0")]
    [InlineData(ComputeBackend.Cuda, 1, "CUDA · device 1")]
    [InlineData(ComputeBackend.Vulkan, -3, "Vulkan · device 0")]
    [InlineData(ComputeBackend.Cpu, 2, "CPU")]
    [InlineData(ComputeBackend.Auto, 0, "Automatic")]
    public void AccelerationChip_NamesTheBackendAndDevice(ComputeBackend backend, int device, string expected) =>
        Assert.Equal(expected, SettingsText.AccelerationChip(backend, device));

    [Theory]
    [InlineData(0.38, "38%")]
    [InlineData(0.0, "0%")]
    [InlineData(1.0, "100%")]
    [InlineData(1.7, "100%")]
    [InlineData(-0.2, "0%")]
    [InlineData(0.005, "1%")]
    public void FractionToPercent_RoundsToWholePercentWithoutASpace(double fraction, string expected) =>
        Assert.Equal(
            expected,
            new FractionToPercentConverter().Convert(fraction, typeof(string), string.Empty, System.Globalization.CultureInfo.GetCultureInfo("fr-FR")));

    [Fact]
    public void FractionToPercent_TreatsAnythingElseAsZero()
    {
        var converter = new FractionToPercentConverter();
        Assert.Equal("0%", converter.Convert(null!, typeof(string), string.Empty, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("0%", converter.Convert(double.NaN, typeof(string), string.Empty, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task MainViewModel_SettingsWordingAndChipFollowTheirInputs()
    {
        await using var fixture = await MainWindowViewModelTests.Fixture.CreateAsync();
        var viewModel = fixture.ViewModel;
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        viewModel.SettingsSection = SettingsSection.Acceleration;

        Assert.Equal("Acceleration", viewModel.SettingsSectionTitle);
        Assert.Equal(SettingsText.Description(SettingsSection.Acceleration), viewModel.SettingsSectionDescription);
        Assert.Equal(SettingsText.FooterNote(SettingsSection.Acceleration), viewModel.SettingsFooterNote);
        Assert.Contains(nameof(MainWindowViewModel.SettingsSectionTitle), changed);

        changed.Clear();
        viewModel.Transcription.GpuDeviceIndex = 2;
        Assert.Contains(nameof(MainWindowViewModel.AccelerationChipText), changed);
    }
}
