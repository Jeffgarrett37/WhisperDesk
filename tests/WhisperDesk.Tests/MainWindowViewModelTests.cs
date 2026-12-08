using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Audio.Import;
using WhisperDesk.Core.Models;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription;
using WhisperDesk.Transcription.Acceleration;
using WhisperDesk.Transcription.Models;
using WhisperDesk.Transcription.Search;
using WhisperDesk.Update;

namespace WhisperDesk.Tests;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public async Task Search_FiltersRecordingsByName()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.CreateCompletedRecordingAsync("Weekly Standup");
        await fixture.CreateCompletedRecordingAsync("Sprint Planning");
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.LibrarySearchText = "standup";

        Assert.Single(fixture.ViewModel.Recordings);
        Assert.Equal("Weekly Standup", fixture.ViewModel.Recordings[0].NameLabel);
    }

    [Fact]
    public async Task SortOrder_TogglesBetweenNewestAndOldestFirst()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.CreateCompletedRecordingAsync("Older", DateTimeOffset.Now.AddHours(-2));
        await fixture.CreateCompletedRecordingAsync("Newer", DateTimeOffset.Now);
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.LibrarySortOrder = RecordingSortOrder.Newest;
        Assert.Equal("Newer", fixture.ViewModel.Recordings[0].NameLabel);

        fixture.ViewModel.LibrarySortOrder = RecordingSortOrder.Oldest;
        Assert.Equal("Older", fixture.ViewModel.Recordings[0].NameLabel);
    }

    [Fact]
    public async Task Rename_UpdatesStorageAndRecordingList()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Original Name");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        fixture.ViewModel.RecordingName = "Renamed";
        await fixture.ViewModel.RenameRecordingCommand.ExecuteAsync(null);

        Assert.Equal("Renamed", fixture.ViewModel.CurrentRecording?.DisplayName);
        Assert.Equal("Renamed", fixture.ViewModel.Recordings.Single().NameLabel);
        var reloaded = await fixture.Storage.TryLoadMetadataAsync(Path.Combine(recording.DirectoryPath, "recording.json"));
        Assert.Equal("Renamed", reloaded?.Name);
    }

    [Fact]
    public async Task Delete_DeclinedConfirmation_KeepsRecording()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Keep Me");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        fixture.DialogService.ConfirmDeleteResult = false;

        await fixture.ViewModel.DeleteRecordingCommand.ExecuteAsync(null);

        Assert.True(Directory.Exists(recording.DirectoryPath));
        Assert.NotNull(fixture.ViewModel.CurrentRecording);
        Assert.Single(await fixture.Storage.GetHistoryAsync());
    }

    [Fact]
    public async Task Delete_AcceptedConfirmation_RemovesRecording()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Remove Me");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        fixture.DialogService.ConfirmDeleteResult = true;

        await fixture.ViewModel.DeleteRecordingCommand.ExecuteAsync(null);

        Assert.False(Directory.Exists(recording.DirectoryPath));
        Assert.Null(fixture.ViewModel.CurrentRecording);
        Assert.Empty(await fixture.Storage.GetHistoryAsync());
        Assert.Empty(fixture.ViewModel.Recordings);
    }

    [Fact]
    public async Task Import_ProducesPlayableLibraryEntry()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();
        var sourcePath = Path.Combine(fixture.Temporary.Path, "clip.wav");
        WriteMonoPcmWave(sourcePath);
        fixture.DialogService.AudioImportPath = sourcePath;

        await fixture.ViewModel.ImportRecordingCommand.ExecuteAsync(null);

        Assert.NotNull(fixture.ViewModel.CurrentRecording);
        Assert.True(File.Exists(fixture.ViewModel.CurrentRecording!.MixPath));
        Assert.Equal(fixture.ViewModel.CurrentRecording.MixPath, fixture.Playback.OpenedPath);
        Assert.Single(fixture.ViewModel.Recordings);
    }

    [Fact]
    public async Task TranscriptStatus_PopulatesAfterTranscription()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Transcribe Me");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        Assert.False(fixture.ViewModel.Recordings.Single().HasTranscriptStatus);

        await fixture.ViewModel.Transcription.TranscribeCommand.ExecuteAsync(null);

        Assert.True(fixture.ViewModel.Recordings.Single().HasTranscriptStatus);
        Assert.Equal("Transcribed", fixture.ViewModel.Recordings.Single().TranscriptStatusLabel);
    }

    [Fact]
    public async Task ApplyLibraryFilter_PreservesItemIdentityAcrossFilterChanges()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.CreateCompletedRecordingAsync("Alpha");
        await fixture.CreateCompletedRecordingAsync("Beta");
        await fixture.ViewModel.InitializeAsync();

        var originalItem = fixture.ViewModel.Recordings.Single(item => item.NameLabel == "Alpha");

        fixture.ViewModel.LibrarySearchText = "al";
        var filteredItem = Assert.Single(fixture.ViewModel.Recordings);
        Assert.Same(originalItem, filteredItem);

        fixture.ViewModel.LibrarySearchText = string.Empty;
        Assert.Equal(2, fixture.ViewModel.Recordings.Count);
        Assert.Contains(originalItem, fixture.ViewModel.Recordings);
    }

    [Fact]
    public async Task RefreshHistoryAsync_AssignsCorrectStatusPerRecording()
    {
        await using var fixture = await Fixture.CreateAsync();
        var transcribedRecording = await fixture.CreateCompletedRecordingAsync("Has Transcript");
        var plainRecording = await fixture.CreateCompletedRecordingAsync("No Transcript");
        var transcriptRepository = new TranscriptRepository();
        await transcriptRepository.SaveAsync(transcribedRecording.DirectoryPath, new Transcript
        {
            RecordingId = transcribedRecording.Metadata.Id,
            GeneratedAt = DateTimeOffset.Now,
            Language = "auto",
            Status = TranscriptStatus.Complete,
        });

        await fixture.ViewModel.InitializeAsync();

        var transcribedItem = fixture.ViewModel.Recordings.Single(item => item.Item.Metadata.Id == transcribedRecording.Metadata.Id);
        var plainItem = fixture.ViewModel.Recordings.Single(item => item.Item.Metadata.Id == plainRecording.Metadata.Id);

        Assert.True(transcribedItem.HasTranscriptStatus);
        Assert.False(plainItem.HasTranscriptStatus);
    }

    [Fact]
    public async Task CanDeleteRecording_FalseWhileTranscriptionIsBusy()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Busy During Transcription");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        Assert.True(fixture.ViewModel.CanDeleteRecording);

        fixture.ViewModel.Transcription.IsTranscribing = true;

        Assert.False(fixture.ViewModel.CanDeleteRecording);

        fixture.ViewModel.Transcription.IsTranscribing = false;

        Assert.True(fixture.ViewModel.CanDeleteRecording);
    }

    [Fact]
    public async Task SelectRecording_WhileBusy_DoesNotChangeCurrentRecording()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recordingA = await fixture.CreateCompletedRecordingAsync("A");
        var recordingB = await fixture.CreateCompletedRecordingAsync("B");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recordingA);

        fixture.ViewModel.IsBusy = true;
        var itemB = fixture.ViewModel.Recordings.Single(item => item.Item.Metadata.Id == recordingB.Metadata.Id);
        await fixture.ViewModel.SelectRecordingCommand.ExecuteAsync(itemB);

        Assert.Equal(recordingA.Metadata.Id, fixture.ViewModel.CurrentRecording?.Metadata.Id);
    }

    [Fact]
    public async Task PlaybackScrub_KeepsSliderPositionUntilTheDragEnds()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Scrub Me");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        fixture.ViewModel.BeginPlaybackScrub();
        fixture.ViewModel.PlaybackPositionSeconds = 3; // user drags the thumb

        // A refresh that would normally rewrite the position from the play cursor must be ignored mid-drag.
        fixture.ViewModel.StopPlaybackCommand.Execute(null);
        Assert.Equal(3, fixture.ViewModel.PlaybackPositionSeconds);

        fixture.ViewModel.EndPlaybackScrub();
        Assert.Equal(TimeSpan.FromSeconds(3), fixture.Playback.LastSeek);
    }

    [Fact]
    public async Task NewRecording_WhileBusy_DoesNotClearCurrentRecording()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Keep Selected");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        fixture.ViewModel.IsBusy = true;
        fixture.ViewModel.NewRecordingCommand.Execute(null);

        Assert.NotNull(fixture.ViewModel.CurrentRecording);
        Assert.Equal(recording.Metadata.Id, fixture.ViewModel.CurrentRecording!.Metadata.Id);
    }

    [Fact]
    public async Task Initialize_PopulatesRecoveryNotice_WhenRecordingsWereRecovered()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.RecoveryService.Outcome = new WhisperDesk.Audio.Recovery.RecordingRecoveryOutcome(2, 0);

        await fixture.ViewModel.InitializeAsync();

        Assert.Equal(1, fixture.RecoveryService.CallCount);
        Assert.Equal("Recovered 2 interrupted recordings.", fixture.ViewModel.RecoveryNotice);
    }

    [Fact]
    public async Task Initialize_RecoveryFailure_StillInitializesTheApp()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.CreateCompletedRecordingAsync("Survivor");
        fixture.RecoveryService.ThrowOnRecover = new InvalidOperationException("recovery blew up");

        await fixture.ViewModel.InitializeAsync();

        Assert.Null(fixture.ViewModel.RecoveryNotice);
        Assert.Null(fixture.ViewModel.ErrorMessage);
        Assert.Single(fixture.ViewModel.Recordings);
    }

    [Fact]
    public async Task SettingsPane_TogglesVisibilityAndYieldsOtherPanes()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();
        Assert.True(fixture.ViewModel.IsSetupVisible);
        Assert.False(fixture.ViewModel.IsSettingsVisible);

        fixture.ViewModel.ShowSettingsCommand.Execute(null);

        Assert.True(fixture.ViewModel.IsSettingsVisible);
        Assert.False(fixture.ViewModel.IsSetupVisible);
        Assert.False(fixture.ViewModel.IsMainViewVisible);

        await fixture.ViewModel.CloseSettingsCommand.ExecuteAsync(null);

        Assert.False(fixture.ViewModel.IsSettingsVisible);
        Assert.True(fixture.ViewModel.IsSetupVisible);
    }

    [Fact]
    public async Task DiagnosticsFolderCommands_CallDialogServiceWithConfiguredPaths()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.OpenRecordingsFolderCommand.Execute(null);
        fixture.ViewModel.OpenModelsFolderCommand.Execute(null);
        fixture.ViewModel.OpenLogsFolderCommand.Execute(null);

        Assert.Equal(
            new[] { fixture.Storage.Paths.RecordingsDirectory, fixture.Storage.Paths.ModelsDirectory, fixture.Storage.Paths.LogsDirectory },
            fixture.DialogService.OpenedFolders);
    }

    [Fact]
    public async Task OpenFolder_RevealsMixFileThroughDialogService()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Reveal Me");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        fixture.ViewModel.OpenFolderCommand.Execute(null);

        Assert.Equal(fixture.ViewModel.CurrentRecording!.MixPath, Assert.Single(fixture.DialogService.RevealedFiles));
    }

    [Fact]
    public async Task CopyDiagnostics_WritesVersionAndPathsToClipboard()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.CopyDiagnosticsCommand.Execute(null);

        Assert.NotNull(fixture.Clipboard.LastText);
        Assert.Contains("WhisperDesk", fixture.Clipboard.LastText);
        Assert.Contains(fixture.Storage.Paths.LogsDirectory, fixture.Clipboard.LastText);
    }

    [Fact]
    public async Task CopyDiagnostics_NeverContainsSavedUpdateToken()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.SetUpdateToken("diagnostics-must-not-leak-this-token");
        await fixture.ViewModel.SaveUpdateTokenAsync();

        fixture.ViewModel.CopyDiagnosticsCommand.Execute(null);

        Assert.DoesNotContain("diagnostics-must-not-leak-this-token", fixture.Clipboard.LastText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdateToken_SaveCheckAndClear_UsesCredentialStoreWithoutExposingToken()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.IncludePrereleaseUpdates = true;
        fixture.ViewModel.SetUpdateToken("private-repo-token");

        await fixture.ViewModel.SaveUpdateTokenAsync();
        await fixture.ViewModel.CheckForUpdatesCommand.ExecuteAsync(null);

        Assert.True(fixture.ViewModel.HasSavedUpdateToken);
        Assert.Equal("private-repo-token", fixture.CredentialStore.Token);
        Assert.Equal("private-repo-token", fixture.UpdateService.LastToken);
        Assert.True(fixture.UpdateService.LastIncludePrereleases);

        await fixture.ViewModel.ClearUpdateTokenAsync();

        Assert.False(fixture.ViewModel.HasSavedUpdateToken);
        Assert.Null(fixture.CredentialStore.Token);
    }

    [Fact]
    public async Task StopRecording_AutoTranscribe_FiresWhenEnabledAndModelInstalled()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Auto Transcribe");
        fixture.RecordingService.StopResult = recording;
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.AutoTranscribeAfterRecording = true;
        fixture.ViewModel.CurrentState = RecordingState.Recording;

        await fixture.ViewModel.StopRecordingCommand.ExecuteAsync(null);

        Assert.NotNull(fixture.ViewModel.Transcription.Transcript);
    }

    [Fact]
    public async Task ARecordingThatStopsItself_IsOpenedLikeAnyFinishedRecording()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Stopped by the watchdog");
        fixture.RecordingService.StopResult = recording;
        await fixture.ViewModel.InitializeAsync();
        fixture.RecordingService.SetState(RecordingState.Recording);
        fixture.ViewModel.RefreshLiveValues();
        Assert.Equal(RecordingState.Recording, fixture.ViewModel.CurrentState);

        // The service finishes on its own (no Stop command was pressed).
        fixture.RecordingService.SetState(RecordingState.Completed);
        fixture.ViewModel.RefreshLiveValues();
        await WaitUntilAsync(() => fixture.ViewModel.CurrentRecording is not null && !fixture.ViewModel.IsBusy);

        Assert.Equal(recording.Metadata.Id, fixture.ViewModel.CurrentRecording!.Metadata.Id);
        Assert.Contains(fixture.ViewModel.Recordings, row => row.Item.Metadata.Id == recording.Metadata.Id);
        Assert.Equal(1, fixture.RecordingService.LastRecordingReads);

        // The next ticks must not open it again.
        fixture.ViewModel.RefreshLiveValues();
        fixture.ViewModel.RefreshLiveValues();
        Assert.Equal(1, fixture.RecordingService.LastRecordingReads);
    }

    [Fact]
    public async Task ARecordingTheUserStopped_IsNotHandledAgainAsAnAutomaticStop()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Stopped by the user");
        fixture.RecordingService.StopResult = recording;
        await fixture.ViewModel.InitializeAsync();
        fixture.RecordingService.SetState(RecordingState.Recording);
        fixture.ViewModel.RefreshLiveValues();

        await fixture.ViewModel.StopRecordingCommand.ExecuteAsync(null);
        fixture.ViewModel.RefreshLiveValues();

        Assert.Equal(0, fixture.RecordingService.LastRecordingReads);
        Assert.NotNull(fixture.ViewModel.CurrentRecording);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the condition.");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task StopRecording_AutoTranscribe_DoesNotFireWhenDisabled()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("No Auto");
        fixture.RecordingService.StopResult = recording;
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.AutoTranscribeAfterRecording = false;
        fixture.ViewModel.CurrentState = RecordingState.Recording;

        await fixture.ViewModel.StopRecordingCommand.ExecuteAsync(null);

        Assert.Null(fixture.ViewModel.Transcription.Transcript);
    }

    [Fact]
    public async Task StopRecording_AutoTranscribe_DoesNotFireWhenNoModelInstalled()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Auto No Model");
        fixture.RecordingService.StopResult = recording;
        await fixture.ViewModel.InitializeAsync();
        await fixture.ViewModel.Transcription.DeleteModelCommand.ExecuteAsync(null); // removes the only installed model
        fixture.ViewModel.AutoTranscribeAfterRecording = true;
        fixture.ViewModel.CurrentState = RecordingState.Recording;

        await fixture.ViewModel.StopRecordingCommand.ExecuteAsync(null);

        Assert.Null(fixture.ViewModel.Transcription.Transcript);
    }

    [Fact]
    public async Task TagFilters_BuiltWithCounts()
    {
        await using var fixture = await Fixture.CreateAsync();
        var alpha = await fixture.CreateCompletedRecordingAsync("Alpha");
        var beta = await fixture.CreateCompletedRecordingAsync("Beta");
        await fixture.Storage.SetTagsAsync(alpha, ["Interview", "Project X"]);
        await fixture.Storage.SetTagsAsync(beta, ["Interview"]);

        await fixture.ViewModel.InitializeAsync();

        var interview = Assert.Single(fixture.ViewModel.TagFilters, filter => filter.Name == "Interview");
        Assert.Equal(2, interview.Count);
        var projectX = Assert.Single(fixture.ViewModel.TagFilters, filter => filter.Name == "Project X");
        Assert.Equal(1, projectX.Count);
    }

    [Fact]
    public async Task SelectingTagChip_FiltersRecordings()
    {
        await using var fixture = await Fixture.CreateAsync();
        var alpha = await fixture.CreateCompletedRecordingAsync("Alpha");
        await fixture.CreateCompletedRecordingAsync("Beta");
        await fixture.Storage.SetTagsAsync(alpha, ["Interview"]);
        await fixture.ViewModel.InitializeAsync();

        var chip = fixture.ViewModel.TagFilters.Single(filter => filter.Name == "Interview");
        chip.IsSelected = true;

        var remaining = Assert.Single(fixture.ViewModel.Recordings);
        Assert.Equal("Alpha", remaining.NameLabel);
        Assert.True(fixture.ViewModel.HasSelectedTagFilters);

        fixture.ViewModel.ClearTagFiltersCommand.Execute(null);
        Assert.Equal(2, fixture.ViewModel.Recordings.Count);
        Assert.False(fixture.ViewModel.HasSelectedTagFilters);
    }

    [Fact]
    public async Task LibrarySearch_TranscriptOnlyMatch_ShowsSearchHitAndFiltersRecordings()
    {
        await using var fixture = await Fixture.CreateAsync();
        var withMatch = await fixture.CreateCompletedRecordingAsync("Weekly Sync");
        await fixture.CreateCompletedRecordingAsync("Other Meeting");
        await fixture.TranscriptRepository.SaveAsync(withMatch.DirectoryPath, BuildTranscript(
            withMatch.Metadata.Id,
            "let's talk about the unicorn migration plan"));

        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.LibrarySearchText = "unicorn";
        await fixture.ViewModel.LibrarySearchCompletion;

        var remaining = Assert.Single(fixture.ViewModel.Recordings);
        Assert.Equal("Weekly Sync", remaining.NameLabel);
        Assert.True(remaining.HasSearchHit);
        Assert.Contains("unicorn", remaining.SearchHitSnippet, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LibrarySearch_NameOnlyMatch_HasNoSearchHit()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.CreateCompletedRecordingAsync("Weekly Standup");
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.LibrarySearchText = "standup";
        await fixture.ViewModel.LibrarySearchCompletion;

        var remaining = Assert.Single(fixture.ViewModel.Recordings);
        Assert.False(remaining.HasSearchHit);
    }

    [Fact]
    public async Task OpeningTranscriptSearchHit_CarriesQueryIntoTranscriptionSearch()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Weekly Sync");
        await fixture.TranscriptRepository.SaveAsync(recording.DirectoryPath, BuildTranscript(
            recording.Metadata.Id,
            "the unicorn migration plan"));

        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.LibrarySearchText = "unicorn";
        await fixture.ViewModel.LibrarySearchCompletion;

        await fixture.SelectRecordingAsync(recording);

        Assert.Equal("unicorn", fixture.ViewModel.Transcription.SearchText);
    }

    [Fact]
    public async Task OpeningRecordingWithTranscript_SelectsTranscriptTab()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Has Transcript");
        await fixture.TranscriptRepository.SaveAsync(recording.DirectoryPath, BuildTranscript(recording.Metadata.Id, "hello world"));
        await fixture.ViewModel.InitializeAsync();

        await fixture.SelectRecordingAsync(recording);

        Assert.True(fixture.ViewModel.IsTranscriptTabSelected);
        Assert.True(fixture.ViewModel.IsTranscriptPaneVisible);
        Assert.False(fixture.ViewModel.IsRecordingDetailsVisible);
        Assert.False(fixture.ViewModel.IsScrollingContentVisible);
    }

    [Fact]
    public async Task PlayPause_IsNotDisabledWhileATranscriptionRuns()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Playing during transcription");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        fixture.ViewModel.Transcription.IsTranscribing = true;

        Assert.True(fixture.ViewModel.PlayPauseCommand.CanExecute(null));
        fixture.ViewModel.PlayPauseCommand.Execute(null);
        Assert.True(fixture.Playback.IsPlaying);
        Assert.True(fixture.ViewModel.StopPlaybackCommand.CanExecute(null));
        fixture.ViewModel.Transcription.IsTranscribing = false;
    }

    [Fact]
    public async Task PlaybackTicks_MoveTheTranscriptsPlayingRow_AndStopLeavesItInPlace()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Highlight follows");
        await fixture.TranscriptRepository.SaveAsync(recording.DirectoryPath, BuildTranscript(recording.Metadata.Id, "hello world"));
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        fixture.ViewModel.PlayPauseCommand.Execute(null);
        fixture.Playback.Seek(TimeSpan.FromSeconds(2));
        fixture.ViewModel.RefreshLiveValues();
        Assert.Equal("seg-1", fixture.ViewModel.Transcription.PlayingSegment?.Id);

        fixture.ViewModel.StopPlaybackCommand.Execute(null);
        fixture.ViewModel.RefreshLiveValues();
        Assert.Equal("seg-1", fixture.ViewModel.Transcription.PlayingSegment?.Id);
        Assert.False(fixture.ViewModel.Transcription.IsPlaybackActive);
    }

    [Fact]
    public async Task OpeningRecordingWithoutTranscript_SelectsRecordingTab()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("No Transcript");
        await fixture.ViewModel.InitializeAsync();

        await fixture.SelectRecordingAsync(recording);

        Assert.False(fixture.ViewModel.IsTranscriptTabSelected);
        Assert.False(fixture.ViewModel.IsTranscriptPaneVisible);
        Assert.True(fixture.ViewModel.IsRecordingDetailsVisible);
        Assert.True(fixture.ViewModel.IsScrollingContentVisible);
    }

    [Fact]
    public async Task ShowRecordingTabCommand_ThenShowTranscriptTab_TogglesPanes()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Toggle Me");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        Assert.False(fixture.ViewModel.IsTranscriptTabSelected);

        fixture.ViewModel.ShowTranscriptTabCommand.Execute(null);

        Assert.True(fixture.ViewModel.IsTranscriptTabSelected);
        Assert.True(fixture.ViewModel.IsTranscriptPaneVisible);
        Assert.False(fixture.ViewModel.IsRecordingDetailsVisible);

        fixture.ViewModel.ShowRecordingTabCommand.Execute(null);

        Assert.False(fixture.ViewModel.IsTranscriptTabSelected);
        Assert.False(fixture.ViewModel.IsTranscriptPaneVisible);
        Assert.True(fixture.ViewModel.IsRecordingDetailsVisible);
    }

    [Fact]
    public async Task NewRecordingCommand_ClearsTranscriptTab()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Clear Tab");
        await fixture.TranscriptRepository.SaveAsync(recording.DirectoryPath, BuildTranscript(recording.Metadata.Id, "hello world"));
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        Assert.True(fixture.ViewModel.IsTranscriptTabSelected);

        fixture.ViewModel.NewRecordingCommand.Execute(null);

        Assert.False(fixture.ViewModel.IsTranscriptTabSelected);
        Assert.False(fixture.ViewModel.IsTranscriptPaneVisible);
    }

    [Fact]
    public async Task ShowSettings_HidesTranscriptPane_AndRestoresItOnClose()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Settings Toggle");
        await fixture.TranscriptRepository.SaveAsync(recording.DirectoryPath, BuildTranscript(recording.Metadata.Id, "hello world"));
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        Assert.True(fixture.ViewModel.IsTranscriptPaneVisible);

        fixture.ViewModel.ShowSettingsCommand.Execute(null);

        Assert.False(fixture.ViewModel.IsTranscriptPaneVisible);
        Assert.False(fixture.ViewModel.IsRecordingDetailsVisible);

        await fixture.ViewModel.CloseSettingsCommand.ExecuteAsync(null);

        Assert.True(fixture.ViewModel.IsTranscriptPaneVisible);
    }

    [Fact]
    public async Task TranscriptSettings_RoundTripThroughStore()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.Transcription.TranscriptFontSize = 30; // clamps to 24
        fixture.ViewModel.Transcription.ShowTimestamps = false;

        await fixture.ViewModel.CloseSettingsCommand.ExecuteAsync(null);

        var saved = await fixture.SettingsStore.LoadAsync();
        Assert.Equal(24, saved.TranscriptFontSize);
        Assert.False(saved.ShowTranscriptTimestamps);

        var reloaded = fixture.CreateAdditionalViewModel();
        try
        {
            await reloaded.InitializeAsync();

            Assert.Equal(24, reloaded.Transcription.TranscriptFontSize);
            Assert.False(reloaded.Transcription.ShowTimestamps);
        }
        finally
        {
            reloaded.Dispose();
        }
    }

    [Fact]
    public async Task AddTagCommand_NormalizesPersistsAndRejectsBlankOrDuplicate()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Tag Me");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        fixture.ViewModel.NewTagText = "  Interview  ";
        await fixture.ViewModel.AddTagCommand.ExecuteAsync(null);

        Assert.Equal("Interview", Assert.Single(fixture.ViewModel.CurrentRecordingTags));
        Assert.Contains("Interview", fixture.ViewModel.KnownTags);
        Assert.Contains(fixture.ViewModel.TagFilters, filter => filter.Name == "Interview" && filter.Count == 1);
        Assert.Equal(string.Empty, fixture.ViewModel.NewTagText);

        var reloaded = await fixture.Storage.TryLoadMetadataAsync(Path.Combine(recording.DirectoryPath, "recording.json"));
        Assert.NotNull(reloaded);
        Assert.Equal("Interview", Assert.Single(reloaded!.Tags));

        // Rejects a blank tag.
        fixture.ViewModel.NewTagText = "   ";
        await fixture.ViewModel.AddTagCommand.ExecuteAsync(null);
        Assert.Single(fixture.ViewModel.CurrentRecordingTags);

        // Rejects a case-insensitive duplicate.
        fixture.ViewModel.NewTagText = "interview";
        await fixture.ViewModel.AddTagCommand.ExecuteAsync(null);
        Assert.Single(fixture.ViewModel.CurrentRecordingTags);
    }

    [Fact]
    public async Task RemoveTagCommand_PersistsAndRefreshesFilters()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Tag Me");
        await fixture.Storage.SetTagsAsync(recording, ["Interview", "Podcast"]);
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        await fixture.ViewModel.RemoveTagCommand.ExecuteAsync("Interview");

        Assert.Equal("Podcast", Assert.Single(fixture.ViewModel.CurrentRecordingTags));
        Assert.DoesNotContain(fixture.ViewModel.TagFilters, filter => filter.Name == "Interview");
        var reloaded = await fixture.Storage.TryLoadMetadataAsync(Path.Combine(recording.DirectoryPath, "recording.json"));
        Assert.NotNull(reloaded);
        Assert.Equal("Podcast", Assert.Single(reloaded!.Tags));
    }

    [Fact]
    public async Task TranscriptChangeOnCurrentRecording_ReindexesAndUpdatesSearch()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Live Notes");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        fixture.ViewModel.LibrarySearchText = "griffin";
        await fixture.ViewModel.LibrarySearchCompletion;
        Assert.Empty(fixture.ViewModel.Recordings);

        var transcript = BuildTranscript(recording.Metadata.Id, "griffin approved the budget");
        await fixture.TranscriptRepository.SaveAsync(recording.DirectoryPath, transcript);

        // Mirrors how a real transcription completes: TranscriptionViewModel.Transcript changes,
        // which MainWindowViewModel observes and re-indexes through LibrarySearchCompletion.
        fixture.ViewModel.Transcription.Transcript = transcript;
        await fixture.ViewModel.LibrarySearchCompletion;

        var match = Assert.Single(fixture.ViewModel.Recordings);
        Assert.True(match.HasSearchHit);
    }

    private static Transcript BuildTranscript(string recordingId, string segmentText) => new()
    {
        RecordingId = recordingId,
        GeneratedAt = DateTimeOffset.Now,
        Language = "auto",
        Status = TranscriptStatus.Complete,
        Segments =
        [
            new TranscriptSegment
            {
                Id = "seg-1",
                Source = TranscriptSource.You,
                Start = TimeSpan.FromSeconds(1),
                End = TimeSpan.FromSeconds(4),
                OriginalText = segmentText,
                Text = segmentText,
            },
        ],
    };

    private static void WriteMonoPcmWave(string path)
    {
        using var writer = new NAudio.Wave.WaveFileWriter(path, new NAudio.Wave.WaveFormat(16_000, 16, 1));
        writer.Write(new byte[16_000 * sizeof(short)]);
    }

    internal sealed class Fixture : IAsyncDisposable
    {
        private Fixture(
            TemporaryDirectory temporary,
            RecordingStorage storage,
            IRecordingImportService importService,
            FakeDesktopDialogService dialogService,
            FakePlaybackService playback,
            FakeRecordingRecoveryService recoveryService,
            FakeClipboardService clipboard,
            StubRecordingService recordingService,
            InMemoryUpdateCredentialStore credentialStore,
            StubUpdateService updateService,
            TranscriptRepository transcriptRepository,
            ITranscriptSearchIndex searchIndex,
            InMemorySettingsStore settingsStore,
            MainWindowViewModel viewModel)
        {
            Temporary = temporary;
            Storage = storage;
            ImportService = importService;
            DialogService = dialogService;
            Playback = playback;
            RecoveryService = recoveryService;
            Clipboard = clipboard;
            RecordingService = recordingService;
            CredentialStore = credentialStore;
            UpdateService = updateService;
            TranscriptRepository = transcriptRepository;
            SearchIndex = searchIndex;
            SettingsStore = settingsStore;
            ViewModel = viewModel;
        }

        public TemporaryDirectory Temporary { get; }

        public RecordingStorage Storage { get; }

        public IRecordingImportService ImportService { get; }

        public FakeDesktopDialogService DialogService { get; }

        public FakePlaybackService Playback { get; }

        public FakeRecordingRecoveryService RecoveryService { get; }

        public FakeClipboardService Clipboard { get; }

        public StubRecordingService RecordingService { get; }

        public InMemoryUpdateCredentialStore CredentialStore { get; }

        public StubUpdateService UpdateService { get; }

        public TranscriptRepository TranscriptRepository { get; }

        public ITranscriptSearchIndex SearchIndex { get; }

        public InMemorySettingsStore SettingsStore { get; }

        public MainWindowViewModel ViewModel { get; }

        public static Task<Fixture> CreateAsync(WhisperDesk.Audio.Monitoring.IInputLevelMonitor? inputLevelMonitor = null)
        {
            var temporary = new TemporaryDirectory();
            var appDataPaths = new AppDataPaths(temporary.Path);
            var storage = new RecordingStorage(appDataPaths);
            var transcriptRepository = new TranscriptRepository();
            var searchIndex = new TranscriptSearchIndex(transcriptRepository, NullLogger<TranscriptSearchIndex>.Instance);
            var importService = new RecordingImportService(storage, NullLogger<RecordingImportService>.Instance);
            var dialogService = new FakeDesktopDialogService();
            var playback = new FakePlaybackService();
            var recoveryService = new FakeRecordingRecoveryService();
            var clipboard = new FakeClipboardService();
            var transcription = new TranscriptionViewModel(
                new StubModelManager(),
                new StubTranscriptionEngine(),
                transcriptRepository,
                new TranscriptExporter(),
                playback,
                dialogService,
                clipboard,
                new WhisperAccelerationManager(appDataPaths),
                new StubSpeakerModelManager(),
                new StubSpeechModelManager(),
                NullLogger<TranscriptionViewModel>.Instance);

            var recordingService = new StubRecordingService();
            var credentialStore = new InMemoryUpdateCredentialStore();
            var updateService = new StubUpdateService();
            var settingsStore = new InMemorySettingsStore();
            var viewModel = new MainWindowViewModel(
                new NoOpAudioDeviceService(),
                new NoOpProcessApplicationService(),
                recordingService,
                recoveryService,
                playback,
                settingsStore,
                storage,
                importService,
                dialogService,
                clipboard,
                transcriptRepository,
                new WhisperAccelerationManager(appDataPaths),
                new StubAccelerationPackManager(),
                credentialStore,
                updateService,
                searchIndex,
                AppVersionInfo.FromString("0.2.0-beta.1+test"),
                transcription,
                NullLogger<MainWindowViewModel>.Instance,
                inputLevelMonitor: inputLevelMonitor);

            return Task.FromResult(new Fixture(
                temporary,
                storage,
                importService,
                dialogService,
                playback,
                recoveryService,
                clipboard,
                recordingService,
                credentialStore,
                updateService,
                transcriptRepository,
                searchIndex,
                settingsStore,
                viewModel));
        }

        /// <summary>
        /// Builds a second, independent <see cref="MainWindowViewModel"/> sharing this fixture's
        /// <see cref="SettingsStore"/> (and storage/search index, so it sees the same recordings), for
        /// tests that need to verify a setting persisted by one view model is picked up by another after
        /// a restart. The caller is responsible for disposing the returned view model.
        /// </summary>
        public MainWindowViewModel CreateAdditionalViewModel()
        {
            var transcription = new TranscriptionViewModel(
                new StubModelManager(),
                new StubTranscriptionEngine(),
                TranscriptRepository,
                new TranscriptExporter(),
                new FakePlaybackService(),
                new FakeDesktopDialogService(),
                new FakeClipboardService(),
                new WhisperAccelerationManager(new AppDataPaths(Temporary.Path)),
                new StubSpeakerModelManager(),
                new StubSpeechModelManager(),
                NullLogger<TranscriptionViewModel>.Instance);

            return new MainWindowViewModel(
                new NoOpAudioDeviceService(),
                new NoOpProcessApplicationService(),
                new StubRecordingService(),
                new FakeRecordingRecoveryService(),
                new FakePlaybackService(),
                SettingsStore,
                Storage,
                ImportService,
                new FakeDesktopDialogService(),
                new FakeClipboardService(),
                TranscriptRepository,
                new WhisperAccelerationManager(new AppDataPaths(Temporary.Path)),
                new StubAccelerationPackManager(),
                new InMemoryUpdateCredentialStore(),
                new StubUpdateService(),
                SearchIndex,
                AppVersionInfo.FromString("0.2.0-beta.1+test"),
                transcription,
                NullLogger<MainWindowViewModel>.Instance);
        }

        public async Task<RecordingCatalogItem> CreateCompletedRecordingAsync(string name, DateTimeOffset? createdAt = null)
        {
            var timestamp = createdAt ?? DateTimeOffset.Now;
            var paths = await Storage.CreateSessionAsync(timestamp);
            var metadata = new RecordingMetadata
            {
                Id = paths.Id,
                CreatedAt = timestamp,
                Name = name,
                State = RecordingState.Completed,
                DurationMs = 3_000,
                MixFile = "mix.wav",
                Microphone = new MicrophoneMetadata { Enabled = true, File = "mic.wav" },
                ComputerAudio = new ComputerAudioMetadata { Mode = ComputerAudioMode.None },
            };
            await File.WriteAllBytesAsync(paths.MixFile, [0]);
            await Storage.SaveMetadataAsync(paths, metadata);
            return new RecordingCatalogItem(paths.DirectoryPath, metadata);
        }

        public async Task SelectRecordingAsync(RecordingCatalogItem recording)
        {
            var item = ViewModel.Recordings.Single(candidate => candidate.Item.Metadata.Id == recording.Metadata.Id);
            await ViewModel.SelectRecordingCommand.ExecuteAsync(item);
        }

        public async ValueTask DisposeAsync()
        {
            // A completed transcription or edit schedules a background transcript re-index that
            // reads transcript.json; deleting the temp folder while it is still open fails on a
            // slow CI disk. Wait for it (it catches its own exceptions) before cleaning up.
            await ViewModel.LibrarySearchCompletion;
            ViewModel.Dispose();
            Temporary.Dispose();
        }
    }
}
