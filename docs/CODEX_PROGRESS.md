# Codex Progress

## Checkpoint 0 — Repository and versioning foundation

Status: Complete (2026-09-09)

- Audited the existing Phase 1A recorder without replacing its stable audio pipeline.
- Confirmed Windows build 26200 x64 and project-local .NET SDK 10.0.401.
- Confirmed the Phase 1A dependency graph and NAudio 3.1.0 usage.
- Preserved the explicit recording state machine, wall-clock-paced synchronized source writers, incremental WAV storage, mixed playback, history, settings, logging, and tests.
- Established `0.1.0-beta.1` as the canonical version in `Directory.Build.props` because hardware/manual validation is incomplete.
- Added repository exclusions, line-ending policy, README, changelog, and documentation structure.
- GitHub CLI 2.100.0 is installed, but the saved GitHub authentication token is invalid; remote creation/push is deferred without blocking local development.

Validation: restore succeeded; Release x64 build completed with 0 warnings and 0 errors; all 16 tests passed.

## Checkpoint 1 — Local post-recording transcription

Status: Complete (2026-09-09)

- Added the dedicated `WhisperDesk.Transcription` project with stable Whisper.net 1.9.1 and its CPU runtime.
- Verified model, downloader, processor, language, cancellation, and segment APIs against the installed 1.9.1 reference documentation and official source.
- Added explicit model catalog/state/download/delete management with `.part` safety and `%LOCALAPPDATA%\WhisperDesk\Models` storage.
- Added non-destructive 16 kHz mono PCM preprocessing, sequential microphone/computer processing, `You`/`Computer` labels, overlap-preserving merge, partial-source failures, cancellation, and atomic transcript persistence.
- Added a post-recording WPF flow for model selection/download/removal, language selection, transcription progress, cancel, and persisted transcript status. Auto-transcription remains off.
- Added serialization, schema, corruption, ordering, overlap, missing-source, model-state, preprocessing, source-preservation, and cancellation tests.

Validation: Release x64 build completed with 0 warnings and 0 errors; all 24 tests passed; a controlled launch produced a live `WhisperDesk` window and closed cleanly. No model was downloaded and real inference remains untested.

## Handoff stabilization — Checkpoint 2 groundwork

Status: Stable but checkpoint incomplete (2026-09-09)

- Added tested transcript export formatting and tested managed WAV import foundations.
- Added transcript segment/search/edit/copy/export ViewModel commands plus rename/delete storage foundations; these are not yet wired into the visible checkpoint-2 UI.
- Corrected `.gitignore` so legitimate `src/**/Models` source directories are tracked on Windows.
- Registered all partial-work services and corrected startup logging to use the informational prerelease version.
- Added `AGENTS.md`, `PROJECT_STATUS.md`, and `CLAUDE.md` for the next coding agent.

Validation: Release x64 build completed with 0 warnings and 0 errors; all 26 tests passed; the WPF app created a live main window, enumerated real endpoints/applications, logged no startup exception, and closed cleanly. Hardware capture, model download, and real inference remain NOT TESTED.

## Checkpoint 2 — Transcript and recording library experience

Status: Complete (2026-09-09)

- Wired the existing `TranscriptionViewModel` segment list into `MainWindow.xaml`: click-to-seek timestamps, two-way segment editing with `Save edits`, search with next/previous navigation and match highlighting, copy (timestamped and plain), and export-format selection with `Export`.
- Added recording rename (inline text box + `Rename`) and confirmed delete (`Delete recording`, gated by `IDesktopDialogService.ConfirmRecordingDelete`) to `MainWindowViewModel` and the completed-recording view. Delete now calls the newly public `IPlaybackService.CloseAsync()` first so the open `mix.wav` handle is released before the directory is removed.
- Wired managed WAV/MP3 import (`IRecordingImportService`) into `MainWindowViewModel` and an `Import audio…` sidebar button.
- Added a pure `RecordingLibraryQuery` resolver in `WhisperDesk.Core` (name search + newest/oldest sort, mirroring `DeviceSelectionResolver`), wired into a sidebar search box and sort combo box; the sort order persists via `ApplicationSettings.LibrarySortOrder`.
- Added `ITranscriptRepository.TryGetStatusAsync`, a header-only JSON read that populates a `Transcribed`/`Partial transcript` label per recording row without deserializing every transcript in full.
- Added a `TextBox` style to `App.xaml` (none existed before this checkpoint).
- Extended `WhisperDesk.Tests` with a `WhisperDesk.App` project reference (`UseWPF`) so `MainWindowViewModel` and `TranscriptionViewModel` are covered directly against in-memory fakes for every injected service — no audio hardware, network access, or model download in any test.
- Added storage rename/delete tests (including the existing root-boundary safety check), broadened WAV import coverage (unsupported extension, missing file, 44.1 kHz→48 kHz stereo resampling, 6-channel downmix, byte-identical original preservation, corrupt-file `State=Error` handling), `TryGetStatusAsync` tests, and ViewModel-level tests for search, edit/save, copy, export, seek, rename, delete (declined and accepted), import, and transcript-status propagation.
- Adding `UseWPF` to the test project changes its implicit-usings set (the WindowsDesktop SDK omits `System.IO` from the default list); fixed with one `global using System.IO;` in `GlobalUsings.cs` rather than touching every test file.
- **MP3 import remains untested.** NAudio 3.1.0 (the version pinned in `Directory.Packages.props`) does not include `MediaFoundationEncoder`/`MediaFoundationApi` in this build — confirmed by inspecting its XML docs and DLL contents, not just failing to compile — so no encoder was available at test time to generate a deterministic MP3 fixture without committing a binary or adding a new, unapproved package dependency. `RecordingImportService`'s MP3 path (`AudioFileReader` via Media Foundation decoding) is implemented but unexercised by automated tests.

Validation: `restore`/`build`/`test` all clean — Release x64 build completed with 0 warnings and 0 errors; all 60 tests passed, up from 26 (34 new: 6 `RecordingLibraryQuery`, 5 `RecordingStorage` rename/delete, 6 broadened `RecordingImport`, 4 `TryGetStatusAsync`, 6 `TranscriptionViewModel`, 7 `MainWindowViewModel`). A controlled WPF launch after the .NET runtime was installed on this machine produced a live main window titled "WhisperDesk", enumerated one real capture endpoint, one render endpoint, and eight visible applications, logged no error/exception/fatal entries, and closed cleanly via `CloseMainWindow()` within the timeout.

Not tested in this session: MP3 import (see above), actual recording/playback through hardware, model download, and native Whisper inference — unchanged from prior checkpoints and out of scope for checkpoint 2.

## Post-checkpoint-2 review and fixes

Status: Complete (2026-09-09), same day as checkpoint 2

A high-effort multi-agent review of the checkpoint 2 commit (`c0e9ba9`) surfaced 10 findings — 7 correctness bugs, 2 efficiency issues, and 1 architectural/dead-code issue — all independently verified against the actual source before being reported. All 10 were fixed in the same session:

- **Delete-while-transcribing race**: `CanDeleteRecording` now also checks `Transcription.IsBusy`; `DeleteRecordingAsync` now actually awaits the in-flight `TranscribeCommand.ExecutionTask` (observing and logging any exception) instead of firing a cancellation request and immediately deleting the directory.
- **Selection/New-Recording races**: `SelectRecordingAsync` and `NewRecording()` now guard on `IsBusy`; the sidebar recording buttons and "New recording" button now bind `IsEnabled` to a new `IsLibraryActionEnabled` property so they visually disable during an in-flight rename/delete/import.
- **Cross-recording transcript-save race**: `TranscriptionViewModel.TranscribeAsync` now captures the recording's id/directory into locals before any `await`, and uses those locals (not the mutable `recording` field) for the save call, error logging, and for deciding whether to update the UI's displayed transcript — so switching recordings mid-transcription can no longer save the wrong recording's transcript into another recording's folder.
- **`TryGetStatusAsync` uncaught exceptions**: now also catches `InvalidOperationException`/`FormatException` from a malformed `schemaVersion`/`status` field, matching the same tolerant behavior as `TryLoadAsync`, so one bad file can no longer abort the whole library refresh (and, at startup, permanently skip starting the live-polling timer).
- **`HasEdit` trim mismatch**: no longer trims before comparing, so a whitespace/newline-only edit is correctly flagged as edited.
- **`RenameAsync` mutate-before-persist**: the in-memory name is now reverted if the metadata write fails, so a failed rename can be retried instead of silently disabling the Rename button.
- **Sequential status probing**: `RefreshHistoryAsync` now reads every recording's transcript status concurrently via `Task.WhenAll` instead of one at a time.
- **Full collection rebuild per keystroke**: `ApplyLibraryFilter` now syncs the `Recordings` collection with targeted Remove/Insert/Move instead of `Clear()`+rebuild, so the bound `ListBox` no longer discards and regenerates every row (and loses scroll position) on every search keystroke.
- **Dead code / undocumented full-reload pattern**: removed the unused `RecordingListItemViewModel.Refresh()` method and added code comments explaining why rename/delete/import deliberately reload the whole library (no stable object identity between `CurrentRecording` and a library row) while the transcript-status patch after a transcription is a safe, narrower exception (keyed by id, touches only a display field).

11 new regression tests were added covering these fixes (including a deterministic reproduction of the cross-recording save race via a gated fake transcription engine and a save-destination spy repository). Full validation re-run after the fixes: Release x64 build 0 warnings/0 errors, all 71 tests passing (up from 60), and a repeated WPF startup/shutdown smoke test with no logged errors.
