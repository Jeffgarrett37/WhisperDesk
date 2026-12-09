using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.App.Services;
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
    public async Task CanRecord_FalseWhileTranscriptionIsBusy()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();
        var before = fixture.ViewModel.CanRecord;

        fixture.ViewModel.Transcription.IsTranscribing = true;

        Assert.False(fixture.ViewModel.CanRecord);

        fixture.ViewModel.Transcription.IsTranscribing = false;

        Assert.Equal(before, fixture.ViewModel.CanRecord);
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
    public async Task TagManager_ListsEveryTagWithItsRecordingCount()
    {
        await using var fixture = await Fixture.CreateAsync();
        var alpha = await fixture.CreateCompletedRecordingAsync("Alpha");
        var beta = await fixture.CreateCompletedRecordingAsync("Beta");
        await fixture.Storage.SetTagsAsync(alpha, ["Interview", "Project X"]);
        await fixture.Storage.SetTagsAsync(beta, ["interview"]);

        await fixture.ViewModel.InitializeAsync();

        Assert.Equal(2, fixture.ViewModel.ManagedTags.Count);
        var interview = fixture.ViewModel.ManagedTags.Single(tag => string.Equals(tag.Name, "Interview", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, interview.Count);
        Assert.Equal("2 recordings", interview.CountLabel);
        Assert.Equal("1 recording", fixture.ViewModel.ManagedTags.Single(tag => tag.Name == "Project X").CountLabel);
    }

    [Fact]
    public async Task RenameTag_AppliesToEveryRecordingKeepingOrderAndFilterSelection()
    {
        await using var fixture = await Fixture.CreateAsync();
        var alpha = await fixture.CreateCompletedRecordingAsync("Alpha");
        var beta = await fixture.CreateCompletedRecordingAsync("Beta");
        await fixture.Storage.SetTagsAsync(alpha, ["Podcast", "Interview", "Extra"]);
        await fixture.Storage.SetTagsAsync(beta, ["interview"]);
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(alpha);
        fixture.ViewModel.TagFilters.Single(filter => filter.Name.Equals("Interview", StringComparison.OrdinalIgnoreCase)).IsSelected = true;

        var row = fixture.ViewModel.ManagedTags.Single(tag => tag.Name.Equals("Interview", StringComparison.OrdinalIgnoreCase));
        fixture.ViewModel.BeginRenameTagCommand.Execute(row);
        Assert.True(row.IsEditing);
        row.EditText = "  Talk  ";
        await fixture.ViewModel.CommitRenameTagCommand.ExecuteAsync(row);

        var alphaReloaded = await fixture.Storage.TryLoadMetadataAsync(Path.Combine(alpha.DirectoryPath, "recording.json"));
        var betaReloaded = await fixture.Storage.TryLoadMetadataAsync(Path.Combine(beta.DirectoryPath, "recording.json"));
        Assert.Equal(["Podcast", "Talk", "Extra"], alphaReloaded!.Tags);
        Assert.Equal(["Talk"], betaReloaded!.Tags);
        Assert.Equal(["Podcast", "Talk", "Extra"], fixture.ViewModel.CurrentRecordingTags);
        Assert.DoesNotContain(fixture.ViewModel.TagFilters, filter => filter.Name.Equals("Interview", StringComparison.OrdinalIgnoreCase));
        Assert.True(fixture.ViewModel.TagFilters.Single(filter => filter.Name == "Talk").IsSelected);
        Assert.Equal(2, fixture.ViewModel.Recordings.Count);
        Assert.Contains("Renamed", fixture.ViewModel.TagManagerMessage);
    }

    [Fact]
    public async Task RenameTag_ToAnExistingTag_MergesAndAdoptsItsCasing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var alpha = await fixture.CreateCompletedRecordingAsync("Alpha");
        var beta = await fixture.CreateCompletedRecordingAsync("Beta");
        await fixture.Storage.SetTagsAsync(alpha, ["Meet", "Meeting"]);
        await fixture.Storage.SetTagsAsync(beta, ["Meet"]);
        await fixture.ViewModel.InitializeAsync();

        var row = fixture.ViewModel.ManagedTags.Single(tag => tag.Name == "Meet");
        fixture.ViewModel.BeginRenameTagCommand.Execute(row);
        row.EditText = "MEETING";
        await fixture.ViewModel.CommitRenameTagCommand.ExecuteAsync(row);

        var alphaReloaded = await fixture.Storage.TryLoadMetadataAsync(Path.Combine(alpha.DirectoryPath, "recording.json"));
        var betaReloaded = await fixture.Storage.TryLoadMetadataAsync(Path.Combine(beta.DirectoryPath, "recording.json"));
        Assert.Equal(["Meeting"], alphaReloaded!.Tags);
        Assert.Equal(["Meeting"], betaReloaded!.Tags);
        var merged = Assert.Single(fixture.ViewModel.ManagedTags);
        Assert.Equal(("Meeting", 2), (merged.Name, merged.Count));
    }

    [Fact]
    public async Task RenameTag_WithEmptyName_IsRejectedAndChangesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var alpha = await fixture.CreateCompletedRecordingAsync("Alpha");
        await fixture.Storage.SetTagsAsync(alpha, ["Interview"]);
        await fixture.ViewModel.InitializeAsync();

        var row = fixture.ViewModel.ManagedTags.Single();
        fixture.ViewModel.BeginRenameTagCommand.Execute(row);
        row.EditText = "   ";
        await fixture.ViewModel.CommitRenameTagCommand.ExecuteAsync(row);

        Assert.True(row.IsEditing);
        Assert.Contains("empty", fixture.ViewModel.TagManagerMessage);
        Assert.Equal("Interview", Assert.Single(fixture.ViewModel.ManagedTags).Name);

        fixture.ViewModel.CancelRenameTagCommand.Execute(row);
        Assert.False(row.IsEditing);
        Assert.Equal("Interview", row.EditText);
    }

    [Fact]
    public async Task DeleteTag_AsksForConfirmationThenRemovesItEverywhereAndDeselectsTheFilter()
    {
        await using var fixture = await Fixture.CreateAsync();
        var alpha = await fixture.CreateCompletedRecordingAsync("Alpha");
        var beta = await fixture.CreateCompletedRecordingAsync("Beta");
        await fixture.Storage.SetTagsAsync(alpha, ["Interview", "Keep"]);
        await fixture.Storage.SetTagsAsync(beta, ["interview"]);
        await fixture.ViewModel.InitializeAsync();
        fixture.ViewModel.TagFilters.Single(filter => filter.Name.Equals("Interview", StringComparison.OrdinalIgnoreCase)).IsSelected = true;
        var row = fixture.ViewModel.ManagedTags.Single(tag => tag.Name.Equals("Interview", StringComparison.OrdinalIgnoreCase));

        fixture.DialogService.ConfirmDeleteResult = false;
        await fixture.ViewModel.DeleteTagCommand.ExecuteAsync(row);
        Assert.Equal(row.Name, fixture.DialogService.LastConfirmDeleteTag);
        Assert.Equal(2, fixture.ViewModel.ManagedTags.Single(tag => tag.Name.Equals("Interview", StringComparison.OrdinalIgnoreCase)).Count);

        fixture.DialogService.ConfirmDeleteResult = true;
        await fixture.ViewModel.DeleteTagCommand.ExecuteAsync(row);

        var alphaReloaded = await fixture.Storage.TryLoadMetadataAsync(Path.Combine(alpha.DirectoryPath, "recording.json"));
        var betaReloaded = await fixture.Storage.TryLoadMetadataAsync(Path.Combine(beta.DirectoryPath, "recording.json"));
        Assert.Equal(["Keep"], alphaReloaded!.Tags);
        Assert.Empty(betaReloaded!.Tags);
        Assert.Equal("Keep", Assert.Single(fixture.ViewModel.ManagedTags).Name);
        Assert.False(fixture.ViewModel.HasSelectedTagFilters);
        Assert.Equal(2, fixture.ViewModel.Recordings.Count);
    }

    [Fact]
    public async Task DeleteTag_WhenOneRecordingFailsToSave_KeepsGoingAndReportsTheFailure()
    {
        await using var fixture = await Fixture.CreateAsync();
        var alpha = await fixture.CreateCompletedRecordingAsync("Alpha");
        var beta = await fixture.CreateCompletedRecordingAsync("Beta");
        await fixture.Storage.SetTagsAsync(alpha, ["Interview"]);
        await fixture.Storage.SetTagsAsync(beta, ["Interview"]);
        await fixture.ViewModel.InitializeAsync();
        var row = fixture.ViewModel.ManagedTags.Single();

        // Make exactly one recording unsaveable: hold its temporary metadata file open exclusively so the write throws.
        using (new FileStream(
            Path.Combine(alpha.DirectoryPath, "recording.json.tmp"),
            FileMode.Create,
            FileAccess.Write,
            FileShare.None))
        {
            await fixture.ViewModel.DeleteTagCommand.ExecuteAsync(row);
        }

        var betaReloaded = await fixture.Storage.TryLoadMetadataAsync(Path.Combine(beta.DirectoryPath, "recording.json"));
        Assert.Empty(betaReloaded!.Tags);
        Assert.Contains("1 could not be saved", fixture.ViewModel.TagManagerMessage);
        Assert.NotNull(fixture.ViewModel.ErrorMessage);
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

    // ---- Completed-recording sheet (stage C) ---------------------------------------------------------------

    [Theory]
    [InlineData(100, 300, 1, 115)]
    [InlineData(100, 300, -1, 85)]
    [InlineData(10, 300, -1, 0)]
    [InlineData(295, 300, 1, 300)]
    public async Task Skip_MovesFifteenSecondsAndClampsToTheFile(double position, double duration, int direction, double expected)
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Skippable");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        fixture.Playback.Configure(TimeSpan.FromSeconds(position), TimeSpan.FromSeconds(duration));

        if (direction > 0)
        {
            fixture.ViewModel.SkipForwardCommand.Execute(null);
        }
        else
        {
            fixture.ViewModel.SkipBackCommand.Execute(null);
        }

        Assert.Equal(TimeSpan.FromSeconds(expected), fixture.Playback.LastSeek);
        Assert.Equal(expected, fixture.ViewModel.PlaybackPositionSeconds);
    }

    [Fact]
    public async Task Skip_UpdatesTheClockText()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Clock");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        fixture.Playback.Configure(TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(309));

        fixture.ViewModel.SkipBackCommand.Execute(null);

        Assert.Equal("01:25 / 05:09", fixture.ViewModel.PlaybackClockText);
    }

    [Fact]
    public async Task Skip_WithNoRecordingOpenDoesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.SkipForwardCommand.Execute(null);
        fixture.ViewModel.SkipBackCommand.Execute(null);

        Assert.Null(fixture.Playback.LastSeek);
    }

    [Fact]
    public async Task PlayPause_TogglesTheGlyphFlag()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Glyph");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        Assert.False(fixture.ViewModel.IsPlaybackPlaying);
        fixture.ViewModel.PlayPauseCommand.Execute(null);
        Assert.True(fixture.ViewModel.IsPlaybackPlaying);
        fixture.ViewModel.PlayPauseCommand.Execute(null);
        Assert.False(fixture.ViewModel.IsPlaybackPlaying);
    }

    [Fact]
    public async Task OpeningARecording_LoadsItsWaveformInTheBackground()
    {
        var waveform = new FakeWaveformService();
        await using var fixture = await Fixture.CreateAsync(waveformService: waveform);
        var recording = await fixture.CreateCompletedRecordingAsync("With waveform");
        await fixture.ViewModel.InitializeAsync();

        await fixture.SelectRecordingAsync(recording);
        Assert.Empty(fixture.ViewModel.WaveformPeaks);
        var request = Assert.Single(waveform.Requests);
        Assert.Equal(recording.Metadata.Id, request.RecordingId);
        Assert.Equal(recording.MixPath, request.FilePath);
        Assert.Equal(MainWindowViewModel.WaveformBucketCount, request.Buckets);

        request.Complete([0.2f, 0.9f]);
        await fixture.ViewModel.WaveformCompletion;

        Assert.Equal([0.2f, 0.9f], fixture.ViewModel.WaveformPeaks);
    }

    [Fact]
    public async Task SelectingAnotherRecording_CancelsTheScanAndIgnoresItsLateResult()
    {
        var waveform = new FakeWaveformService();
        await using var fixture = await Fixture.CreateAsync(waveformService: waveform);
        var first = await fixture.CreateCompletedRecordingAsync("First");
        var second = await fixture.CreateCompletedRecordingAsync("Second");
        await fixture.ViewModel.InitializeAsync();

        await fixture.SelectRecordingAsync(first);
        var firstRequest = waveform.Requests[0];
        await fixture.SelectRecordingAsync(second);
        var secondRequest = waveform.Requests[1];

        Assert.True(firstRequest.Token.IsCancellationRequested);
        Assert.False(secondRequest.Token.IsCancellationRequested);

        firstRequest.Complete([0.1f]);
        secondRequest.Complete([0.7f, 0.3f]);
        await fixture.ViewModel.WaveformCompletion;

        Assert.Equal([0.7f, 0.3f], fixture.ViewModel.WaveformPeaks);
    }

    [Fact]
    public async Task AFailedWaveformScan_LeavesTheBarsEmptyWithoutAnError()
    {
        var waveform = new FakeWaveformService();
        await using var fixture = await Fixture.CreateAsync(waveformService: waveform);
        var recording = await fixture.CreateCompletedRecordingAsync("Unreadable");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        waveform.Requests[0].Fail(new InvalidDataException("not audio"));
        await fixture.ViewModel.WaveformCompletion;

        Assert.Empty(fixture.ViewModel.WaveformPeaks);
        Assert.Null(fixture.ViewModel.ErrorMessage);
    }

    [Fact]
    public async Task StartingANewRecording_ClearsTheWaveformAndCancelsTheScan()
    {
        var waveform = new FakeWaveformService();
        await using var fixture = await Fixture.CreateAsync(waveformService: waveform);
        var recording = await fixture.CreateCompletedRecordingAsync("Leaving");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        waveform.Requests[0].Complete([0.5f]);
        await fixture.ViewModel.WaveformCompletion;

        fixture.ViewModel.NewRecordingCommand.Execute(null);

        Assert.Empty(fixture.ViewModel.WaveformPeaks);
        Assert.Equal(string.Empty, fixture.ViewModel.CompletedMetaLine);
    }

    [Fact]
    public async Task InlineRename_CommitsOnceAndCancelRestoresTheName()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Before");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        fixture.ViewModel.BeginRenameCommand.Execute(null);
        Assert.True(fixture.ViewModel.IsRenamingRecording);
        fixture.ViewModel.RecordingName = "Discarded";
        fixture.ViewModel.CancelRenameCommand.Execute(null);
        Assert.False(fixture.ViewModel.IsRenamingRecording);
        Assert.Equal("Before", fixture.ViewModel.RecordingName);
        Assert.Equal("Before", fixture.ViewModel.CurrentRecording?.DisplayName);

        fixture.ViewModel.BeginRenameCommand.Execute(null);
        fixture.ViewModel.RecordingName = "After";
        await fixture.ViewModel.CommitRenameCommand.ExecuteAsync(null);
        // The text box collapsing loses focus, which commits again; that echo must be harmless.
        await fixture.ViewModel.CommitRenameCommand.ExecuteAsync(null);

        Assert.False(fixture.ViewModel.IsRenamingRecording);
        Assert.Equal("After", fixture.ViewModel.CurrentRecording?.DisplayName);
        var reloaded = await fixture.Storage.TryLoadMetadataAsync(Path.Combine(recording.DirectoryPath, "recording.json"));
        Assert.Equal("After", reloaded?.Name);
    }

    [Fact]
    public async Task InlineRename_WithABlankNameKeepsTheOldOne()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Keep me");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        fixture.ViewModel.BeginRenameCommand.Execute(null);
        fixture.ViewModel.RecordingName = "   ";
        await fixture.ViewModel.CommitRenameCommand.ExecuteAsync(null);

        Assert.False(fixture.ViewModel.IsRenamingRecording);
        Assert.Equal("Keep me", fixture.ViewModel.CurrentRecording?.DisplayName);
        Assert.Equal("Keep me", fixture.ViewModel.RecordingName);
    }

    [Fact]
    public async Task AddTagChip_OpensCommitsAndCancels()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Taggable");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        fixture.ViewModel.BeginAddTagCommand.Execute(null);
        Assert.True(fixture.ViewModel.IsAddingTag);
        fixture.ViewModel.NewTagText = "typed then abandoned";
        fixture.ViewModel.CancelAddTagCommand.Execute(null);
        Assert.False(fixture.ViewModel.IsAddingTag);
        Assert.Equal(string.Empty, fixture.ViewModel.NewTagText);
        Assert.Empty(fixture.ViewModel.CurrentRecordingTags);

        fixture.ViewModel.BeginAddTagCommand.Execute(null);
        fixture.ViewModel.NewTagText = "interview";
        await fixture.ViewModel.CommitNewTagCommand.ExecuteAsync(null);

        Assert.False(fixture.ViewModel.IsAddingTag);
        Assert.Contains("interview", fixture.ViewModel.CurrentRecordingTags, StringComparer.OrdinalIgnoreCase);
        await fixture.ViewModel.RemoveTagCommand.ExecuteAsync(fixture.ViewModel.CurrentRecordingTags[0]);
        Assert.Empty(fixture.ViewModel.CurrentRecordingTags);
    }

    [Fact]
    public async Task OpeningAnotherRecording_ClosesAnyInlineEditor()
    {
        await using var fixture = await Fixture.CreateAsync();
        var first = await fixture.CreateCompletedRecordingAsync("A");
        var second = await fixture.CreateCompletedRecordingAsync("B");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(first);
        fixture.ViewModel.BeginRenameCommand.Execute(null);
        fixture.ViewModel.BeginAddTagCommand.Execute(null);

        await fixture.SelectRecordingAsync(second);

        Assert.False(fixture.ViewModel.IsRenamingRecording);
        Assert.False(fixture.ViewModel.IsAddingTag);
    }

    [Fact]
    public async Task ExportAs_SetsTheFormatAndWritesTheTranscript()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Exportable");
        await fixture.TranscriptRepository.SaveAsync(recording.DirectoryPath, BuildTranscript(recording.Metadata.Id, "Exported words"));
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        var destination = Path.Combine(fixture.Temporary.Path, "out.md");
        fixture.DialogService.TranscriptExportPath = destination;

        await fixture.ViewModel.ExportTranscriptAsCommand.ExecuteAsync(TranscriptExportFormat.Markdown);

        Assert.Equal(TranscriptExportFormat.Markdown, fixture.ViewModel.Transcription.SelectedExportFormat);
        Assert.Contains("Exported words", await File.ReadAllTextAsync(destination));
    }

    [Fact]
    public async Task ExportAs_WithoutATranscriptDoesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("No transcript");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        var destination = Path.Combine(fixture.Temporary.Path, "none.srt");
        fixture.DialogService.TranscriptExportPath = destination;

        await fixture.ViewModel.ExportTranscriptAsCommand.ExecuteAsync(TranscriptExportFormat.Srt);

        Assert.False(File.Exists(destination));
        Assert.NotEqual(TranscriptExportFormat.Srt, fixture.ViewModel.Transcription.SelectedExportFormat);
    }

    [Fact]
    public async Task OpenModelSettings_ShowsSettingsOnTheModelsSection()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();

        fixture.ViewModel.OpenModelSettingsCommand.Execute(null);

        Assert.True(fixture.ViewModel.IsSettingsVisible);
        Assert.Equal(SettingsSection.Models, fixture.ViewModel.SettingsSection);
    }

    [Fact]
    public async Task MetaLineAndFooter_FollowTheRecordingAndItsTranscript()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Described");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        Assert.EndsWith("· 3s · mic", fixture.ViewModel.CompletedMetaLine);
        Assert.Equal("mix.wav", fixture.ViewModel.CompletedFilesLine);
        Assert.Equal("mix.wav", fixture.ViewModel.PlaybackFileName);

        var changed = new List<string?>();
        fixture.ViewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var transcript = BuildTranscript(recording.Metadata.Id, "hello");
        transcript.Speakers.Add(new TranscriptSpeaker { Id = "you", Name = "You", Source = TranscriptSource.You });
        transcript.Speakers.Add(new TranscriptSpeaker { Id = "computer-1", Name = "Speaker 1", Source = TranscriptSource.Computer });
        await fixture.TranscriptRepository.SaveAsync(recording.DirectoryPath, transcript);
        fixture.ViewModel.Transcription.Transcript = transcript;

        Assert.Contains(nameof(MainWindowViewModel.CompletedMetaLine), changed);
        Assert.EndsWith("· mic · 2 speakers", fixture.ViewModel.CompletedMetaLine);
        Assert.Equal("mix.wav · transcript.json", fixture.ViewModel.CompletedFilesLine);
    }

    [Fact]
    public async Task TranscriptToolbar_MetaLineFollowsTheTranscriptAndTheHeaderHidesOnTheTranscriptTab()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Toolbar");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);

        Assert.Equal("3s", fixture.ViewModel.TranscriptMetaLine);
        Assert.True(fixture.ViewModel.IsRecordingDetailsVisible);

        var transcript = BuildTranscript(recording.Metadata.Id, "hello");
        transcript.Speakers.Add(new TranscriptSpeaker { Id = "you", Name = "You", Source = TranscriptSource.You });
        transcript.Speakers.Add(new TranscriptSpeaker { Id = "computer-1", Name = "Speaker 1", Source = TranscriptSource.Computer });
        var changed = new List<string?>();
        fixture.ViewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        fixture.ViewModel.Transcription.Transcript = transcript;

        Assert.Contains(nameof(MainWindowViewModel.TranscriptMetaLine), changed);
        Assert.StartsWith("3s · 2 speakers", fixture.ViewModel.TranscriptMetaLine);

        // The completed header (title, meta, tabs) is the Recording tab's; the transcript pane replaces it.
        fixture.ViewModel.ShowTranscriptTabCommand.Execute(null);
        Assert.True(fixture.ViewModel.IsTranscriptPaneVisible);
        Assert.False(fixture.ViewModel.IsRecordingDetailsVisible);
        fixture.ViewModel.ShowRecordingTabCommand.Execute(null);
        Assert.True(fixture.ViewModel.IsRecordingDetailsVisible);
    }

    [Fact]
    public async Task PlaybackSpeedButton_CyclesThroughTheRatesAndShowsThem()
    {
        await using var fixture = await Fixture.CreateAsync();

        Assert.Equal("1.0×", fixture.ViewModel.PlaybackRateLabel);
        Assert.True(fixture.ViewModel.CyclePlaybackRateCommand.CanExecute(null));

        var seen = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            fixture.ViewModel.CyclePlaybackRateCommand.Execute(null);
            seen.Add(fixture.ViewModel.PlaybackRateLabel);
        }

        Assert.Equal(["1.25×", "1.5×", "2.0×", "0.75×", "1.0×"], seen);
        Assert.Equal(1.0, fixture.Playback.PlaybackRate);
    }

    [Fact]
    public async Task TranscriptionCard_StatusChipAndActionsFollowTheState()
    {
        await using var fixture = await Fixture.CreateAsync();
        var recording = await fixture.CreateCompletedRecordingAsync("Card");
        await fixture.ViewModel.InitializeAsync();
        await fixture.SelectRecordingAsync(recording);
        var transcription = fixture.ViewModel.Transcription;

        Assert.Equal("Not transcribed", transcription.StatusChipText);
        Assert.Equal(RowChipKind.Neutral, transcription.StatusChipKind);
        Assert.True(transcription.ShowTranscribeAction || transcription.ShowPrimaryDownload);
        Assert.False(transcription.ShowOpenTranscriptAction);

        var transcript = BuildTranscript(recording.Metadata.Id, "hi");
        transcription.Transcript = transcript;

        Assert.StartsWith("Done · ", transcription.StatusChipText);
        Assert.Equal(RowChipKind.Success, transcription.StatusChipKind);
        Assert.True(transcription.ShowOpenTranscriptAction);
        Assert.False(transcription.ShowTranscribeAction);
        Assert.False(transcription.ShowPrimaryDownload);
        Assert.True(transcription.ShowRetranscribeAction || transcription.ShowSecondaryDownload);
    }

    [Fact]
    public async Task TranscriptionCard_SensitivityIsAdjustableOnlyForAutomaticSpeakerCounts()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();
        var transcription = fixture.ViewModel.Transcription;

        transcription.IdentifySpeakers = true;
        transcription.ExpectedSpeakerCount = 0;
        Assert.True(transcription.CanAdjustMatchSensitivity);

        transcription.ExpectedSpeakerCount = 3;
        Assert.False(transcription.CanAdjustMatchSensitivity);

        transcription.ExpectedSpeakerCount = 0;
        transcription.IdentifySpeakers = false;
        Assert.False(transcription.CanAdjustMatchSensitivity);

        transcription.SpeakerMatchThreshold = 0.55;
        Assert.Equal("Match sensitivity 0.55", transcription.MatchSensitivityLabel);
    }

    [Fact]
    public async Task TranscriptionCard_NotesAMissingSpeakerOrSilenceModel()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ViewModel.InitializeAsync();
        var transcription = fixture.ViewModel.Transcription;

        transcription.IdentifySpeakers = true;
        transcription.ExpectedSpeakerCount = 0;

        // The stubs report the speaker models installed and the silence model missing.
        Assert.True(transcription.HasMissingModelsNote);
        Assert.Equal(
            "The silence-detection model is not installed, so silent stretches are transcribed too.",
            transcription.MissingModelsNote);

        // With speaker identification off the silence model is still the only thing worth mentioning.
        transcription.IdentifySpeakers = false;
        Assert.Contains("silence-detection", transcription.MissingModelsNote);
    }

    private sealed class FakeWaveformService : WhisperDesk.Audio.Waveform.IWaveformService
    {
        public List<Request> Requests { get; } = [];

        public Task<IReadOnlyList<float>> GetPeaksAsync(string recordingId, string filePath, int bucketCount, CancellationToken cancellationToken = default)
        {
            var request = new Request(recordingId, filePath, bucketCount, cancellationToken);
            Requests.Add(request);
            return request.Completion.Task.WaitAsync(cancellationToken);
        }

        public void Forget(string recordingId)
        {
        }

        public sealed class Request(string recordingId, string filePath, int buckets, CancellationToken token)
        {
            public string RecordingId { get; } = recordingId;

            public string FilePath { get; } = filePath;

            public int Buckets { get; } = buckets;

            public CancellationToken Token { get; } = token;

            public TaskCompletionSource<IReadOnlyList<float>> Completion { get; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public void Complete(float[] peaks) => Completion.TrySetResult(peaks);

            public void Fail(Exception exception) => Completion.TrySetException(exception);
        }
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
            MainWindowViewModel viewModel,
            FakeGlobalHotkeyService hotkeys)
        {
            Hotkeys = hotkeys;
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

        public FakeGlobalHotkeyService Hotkeys { get; }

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

        /// <summary>The batch transcription queue, when the fixture was built with a queue runner; otherwise null.</summary>
        public WhisperDesk.App.Services.TranscriptionQueueService? Queue { get; init; }

        public IModelManager ModelManager { get; init; } = new StubModelManager();

        public static Task<Fixture> CreateAsync(
            WhisperDesk.Audio.Monitoring.IInputLevelMonitor? inputLevelMonitor = null,
            WhisperDesk.Audio.Waveform.IWaveformService? waveformService = null,
            IModelManager? modelManager = null,
            NoOpAudioDeviceService? deviceService = null,
            TimeProvider? timeProvider = null,
            WhisperDesk.Audio.Compression.IRecordingCompressionScheduler? compressionScheduler = null,
            ITranscriptionJobRunner? queueRunner = null,
            ITranscriptionEngine? transcriptionEngine = null)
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
            var resolvedModelManager = modelManager ?? new StubModelManager();
            var resolvedEngine = transcriptionEngine ?? new StubTranscriptionEngine();
            var queue = queueRunner is null
                ? null
                : new TranscriptionQueueService(queueRunner, resolvedModelManager, NullLogger<TranscriptionQueueService>.Instance);
            var transcription = new TranscriptionViewModel(
                resolvedModelManager,
                resolvedEngine,
                transcriptRepository,
                new TranscriptExporter(),
                playback,
                dialogService,
                clipboard,
                new WhisperAccelerationManager(appDataPaths),
                new StubSpeakerModelManager(),
                new StubSpeechModelManager(),
                new StubSpeakerReidentifier(),
                NullLogger<TranscriptionViewModel>.Instance);

            var recordingService = new StubRecordingService();
            var credentialStore = new InMemoryUpdateCredentialStore();
            var updateService = new StubUpdateService();
            var settingsStore = new InMemorySettingsStore();
            var hotkeys = new FakeGlobalHotkeyService();
            var viewModel = new MainWindowViewModel(
                deviceService ?? new NoOpAudioDeviceService(),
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
                inputLevelMonitor: inputLevelMonitor,
                waveformService: waveformService,
                timeProvider: timeProvider,
                globalHotkeyService: hotkeys,
                compressionScheduler: compressionScheduler,
                transcriptionQueue: queue);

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
                viewModel,
                hotkeys)
            {
                Queue = queue,
                ModelManager = resolvedModelManager,
            });
        }

        /// <summary>
        /// Builds a second, independent <see cref="MainWindowViewModel"/> sharing this fixture's
        /// <see cref="SettingsStore"/> (and storage/search index, so it sees the same recordings), for
        /// tests that need to verify a setting persisted by one view model is picked up by another after
        /// a restart. The caller is responsible for disposing the returned view model.
        /// </summary>
        public MainWindowViewModel CreateAdditionalViewModel(FakeGlobalHotkeyService? hotkeys = null)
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
                new StubSpeakerReidentifier(),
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
                NullLogger<MainWindowViewModel>.Instance,
                globalHotkeyService: hotkeys);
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
            if (Queue is not null)
            {
                await Queue.StopAsync();
            }

            await ViewModel.LibrarySearchCompletion;
            ViewModel.Dispose();
            Temporary.Dispose();
        }
    }
}
