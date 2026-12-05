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

## Checkpoint 3 — settings, reliability, and polish

Status: Complete (2026-09-09)

Delivered in three commits.

### Slice A — crash recovery

- `IRecordingStorage.GetInterruptedAsync` returns recordings whose state is `Preparing`/`Recording`/`Stopping`; `Error` is excluded so handled-failure diagnostic evidence is never rewritten.
- `WhisperDesk.Audio.Recovery.WavHeaderRepair`: pure byte-level RIFF fixup that walks the chunk list from offset 12 (no fixed `data` offset — IEEE-float files carry extended `fmt `/`fact` chunks), recomputes `dataSize` as `fileLength − dataPayloadOffset` rounded down to a whole 8-byte frame, rewrites the `data` and RIFF size fields, and returns `Repaired`/`AlreadyValid` (no write)/`Unrecoverable`. Never throws for a malformed file.
- `RecordingRecoveryService`: repairs `mic.wav`/`computer.wav` where enabled, computes `targetFrames = max(micFrames, computerFrames)`, regenerates `mix.wav` by reusing `SynchronizedMixWriter.CreateAsync` verbatim, and finalizes metadata (`DurationMs`, `MixFile`, `State = Completed`, `Recovered = true`, recovery note appended to `Errors`). A folder with no usable source audio becomes `State = Error` rather than staying stuck in `Recording`.
- `RecordingMetadata.Recovered` (backward compatible — `System.Text.Json` defaults the missing property).
- `MainWindowViewModel.InitializeAsync` runs recovery before `RefreshHistoryAsync`, gated on the new `RecoverInterruptedRecordingsOnStartup` setting, guarded per-recording (in the service) and as a whole (in the ViewModel) so it can never abort startup or skip `uiTimer.Start()`. Header `RecoveryNotice` text and a **Recovered** chip on the library row.

### Slice B — settings screen

- Fourth pane in the existing boolean-visibility shell (`IsSettingsVisible` gates the other panes and a new `IsMainViewVisible`); sidebar-footer **Settings** button opens it, **Back** closes and persists. No new `Window`/DI wiring.
- Sections: default model/language + **auto-transcribe after recording**, default library sort, default transcript export format, crash-recovery toggle, storage paths with **Open folder** buttons, **Copy diagnostics** (version/OS/arch/paths/count via `IClipboardService`), and About (version, OS, architecture, license status).
- Wired the previously dead `ApplicationSettings.AutomaticallyTranscribeAfterRecording`: `StopRecordingAsync` runs the transcribe command strictly after `OpenRecordingAsync`/`RefreshHistoryAsync` and only when `TranscriptionViewModel.CanTranscribe` is already true (installed model), so it never downloads and never loads Whisper during capture.
- New settings: `DefaultExportFormat` (string, mirroring the model/language fields so `WhisperDesk.Core` never references `WhisperDesk.Transcription`), `RecoverInterruptedRecordingsOnStartup`, `WindowLeft`/`WindowTop`/`WindowMaximized`.
- `IDesktopDialogService` gained `OpenFolder`/`RevealFile`; the inline `Process.Start` in `MainWindowViewModel.OpenFolder` moved into `DesktopDialogService`, so all four folder actions are testable through `FakeDesktopDialogService`.
- `App.xaml` gained a dark-palette `CheckBox` style (required by the pane), plus `ToolTip` and `ScrollBar` styles.

### Slice C — polish

- **Icon**: `tools/WhisperDesk.IconGenerator` (standalone, not in `WhisperDesk.sln`) renders `src/WhisperDesk.App/Assets/whisperdesk.ico` (16/32/48/256) from in-box WPF imaging plus a ~40-line ICO writer — no NuGet package. The committed `.ico` (~10 KB) is the deliberate single binary-asset exception; the generator makes it reproducible. `<ApplicationIcon>` and the window `Icon` are wired.
- **DPI**: `app.manifest` now declares `PerMonitorV2` (`true/PM` downlevel).
- **Single-instance guard**: named `Mutex` + `EventWaitHandle`; a second launch signals the first (a background listener thread restores/foregrounds the window) and exits.
- **Keyboard shortcuts**: `Ctrl+R/S/P/N/I`, `F1` via `Window.InputBindings`.
- **Window placement**: `WindowLeft`/`WindowTop`/`WindowState` two-way bound; restore clamps against `SystemParameters.VirtualScreen*`; close persists `RestoreBounds`.
- **Accessibility**: `AutomationProperties.Name` + `ToolTip` on the primary controls.

Note on the plan's slice boundaries: `RecoverInterruptedRecordingsOnStartup` (a Slice B field) is added in commit 1 because Slice A's startup gating needs it, and the `CheckBox` style (nominally Slice C) is added in commit 2 because the settings pane requires it. The `ToolTip`/`ScrollBar` styles and window-placement settings landed in commit 3 as planned.

Validation: `restore`/`build`/`test` all clean — Release x64 build 0 warnings, 0 errors; **94 tests pass**, up from 71 (23 new: 6 `WavHeaderRepairTests`, 5 `RecordingRecoveryTests`, 1 `RecordingStorage.GetInterruptedAsync`, 2 `SettingsTests`, 9 `MainWindowViewModelTests`). WPF smoke test on the Release exe: a live window titled "WhisperDesk", the settings pane opened and closed via UI Automation, a second launch exited immediately (single-instance guard) while the first stayed alive, the first closed cleanly via `CloseMainWindow()` (exit code 0), and today's `whisperdesk-*.jsonl` contained no `Error`/`Fatal` entries.

Not tested in this session (unchanged from prior checkpoints): actual recording/playback through hardware, long-duration synchronization, MP3 import, model download, native Whisper inference, and a real kill-mid-recording recovery run (it captures live audio; the automated `RecordingRecoveryTests` are the mandatory coverage).

## Checkpoint 4 — packaging, installer, and CI

Status: Complete (2026-09-09)

- Added `scripts/publish.ps1`, which reads `Directory.Build.props`, publishes a self-contained `win-x64` WPF application, preserves Whisper.net's required `runtimes/win-x64` topology while pruning other Windows architectures, rejects debug docs/config leftovers/model files, probes the native loader, and creates the portable ZIP.
- Added `VersionSourceTests` and `InstallerDefinitionTests`, bringing the suite to 97 tests and enforcing that installer/scripts/workflows do not hardcode the canonical version or define another MSBuild `<Version>` element, and that the installer remains per-user without active user-data deletion entries.
- Installed Inno Setup 6.7.3 with winget and added a fixed-AppId, x64-only, per-user/no-elevation installer. The installer creates a Start Menu shortcut plus an unchecked optional desktop shortcut. Its uninstall section is deliberately empty so `%LOCALAPPDATA%\WhisperDesk` survives.
- Added GitHub Actions CI for push/PR/manual runs: warning-as-error Release x64 build, tests and seven-day test-result artifacts; every run validates packaging, while non-PR runs also upload seven-day portable/installer artifacts.

Measured locally: Release x64 build completed with 0 warnings and 0 errors; all 97 tests passed. The self-contained publish is 210,589,835 bytes (200.83 MiB), the portable ZIP is 85,003,706 bytes (81.07 MiB), and the unsigned Setup executable is 58,661,099 bytes (55.94 MiB). The publish-time native Whisper loader probe succeeded. The published executable opened a live `WhisperDesk` window and closed cleanly, and the current log contained no Error/Fatal entries. Native computer-use support was unavailable, so the Settings-pane click was not repeated against this published layout; its behavior remains covered by tests and the checkpoint-3 smoke run.

The installer was compiled and inspected but WhisperDesk was not installed. Installer lifecycle/user-data survival and portable launch on a clean machine without the .NET Desktop Runtime remain not performed. Post-review GitHub Actions run [34431492668](https://github.com/Jeffgarrett37/WhisperDesk/actions/runs/34431492668) was observed through completion: `build-test` and the hardened `package` job both succeeded and uploaded their seven-day artifacts.

## Checkpoint 5 — release automation

Status: Complete (2026-09-10)

- Added `.github/workflows/release.yml`: a linear `windows-latest` workflow triggered by `v*` tag pushes or manual dry runs. It restores, performs a warning-as-error Release x64 build, runs the hardware-independent tests itself, builds the portable ZIP and installer from the same commit, writes SHA256 checksums, and uploads the distribution bundle.
- Tag pushes are checked against the canonical version by `scripts/verify-release-tag.ps1`. Release creation requires both a push event and a `refs/tags/v` ref, and uses the GitHub CLI with the repository token. Versions with a prerelease suffix are auto-published as prereleases; a manual dispatch cannot publish.
- Added `scripts/write-checksums.ps1` and extracted shared Inno Setup discovery/installation into `scripts/ensure-inno-setup.ps1`, which is now used by both CI and release workflows.
- Added focused `ReleaseWorkflowTests` for the write permission, `v*` trigger, manual trigger, push-and-version-tag publishing guard, and mandatory pre-package test step.

Local validation: restore succeeded; Release x64 build completed with 0 warnings and 0 errors; all 100 tests passed. The tag verifier accepted the version derived from `Directory.Build.props` and rejected a deliberately wrong tag. The checksum writer listed the existing portable ZIP and installer and excluded its own manifest.

Authorized GitHub Actions dry run [34472993494](https://github.com/Jeffgarrett37/WhisperDesk/actions/runs/34472993494) was observed through completion. It completed with 0 warnings, 0 errors, and all 100 tests passing, then uploaded `WhisperDesk-0.1.0-beta.1-win-x64-portable.zip` (85,003,682 bytes), `WhisperDesk-Setup-0.1.0-beta.1.exe` (58,660,036 bytes), and `SHA256SUMS.txt` (215 bytes). Both downloaded asset hashes matched the manifest. The tag verification and release-creation steps were skipped as designed; GitHub's release list, the local tag list, and the remote tag list remained empty afterward.

Not tested in this checkpoint: the real tag-triggered publishing path, installer lifecycle/user-data survival, clean-machine portable launch, MP3 import, actual recording/playback through hardware, long-duration synchronization, model download, native Whisper inference, transcription cancellation during real inference, or a real kill-mid-recording recovery run.

### Post-checkpoint-5 review and fixes

A review of the complete `17422e2..4c6fa6f` release-automation diff found and fixed three issues:

- **Manual-dispatch publishing escape:** `workflow_dispatch` accepts a branch or tag ref, but release creation originally checked only for `refs/tags/v`. A manual run targeting a tag could therefore enter `gh release create` while also skipping tag/version verification. Publishing now requires both `github.event_name == 'push'` and the version-tag ref.
- **Missing safety regression coverage:** the workflow tests now require the push-event/tag-ref conjunction, explicitly retain the manual trigger, and assert that `dotnet test` runs before packaging.
- **Case-sensitive checksum self-exclusion:** the checksum writer now excludes `SHA256SUMS.txt` with ordinal case-insensitive comparison, matching Windows filesystem semantics.

Post-review validation: the five focused release-workflow tests passed; the checksum writer produced the same two-entry manifest on consecutive runs; Release x64 build completed with 0 warnings and 0 errors; all 102 tests passed.

## Checkpoint 6 — Beta acceptance-gate readiness

Status: Complete (2026-09-10)

- Added `scripts/verify-recording.ps1`, a Windows PowerShell 5.1-compatible verifier for Completed metadata, referenced-file presence, 48 kHz stereo 32-bit IEEE-float format, RIFF/data-header integrity, source/mix/metadata durations, and peak/RMS levels. A compiled in-box C# analyzer streams large WAVs; if compilation fails, deterministic decimation scans at most about two million frames including both two-second edges and labels every measurement as estimated.
- Added `scripts/collect-acceptance-evidence.ps1`, which writes environment details, copied `recording.json`, verifier JSON, filtered Error/Fatal timestamps/messages/exceptions, and model filenames/sizes to the gitignored `artifacts/acceptance/` tree. It never copies WAVs, transcript text, model bytes, or full logs, and refuses an output path under `docs/`.
- Added seven normal-suite integration tests that invoke Windows PowerShell 5.1: healthy microphone+computer, excessive duration spread, silent enabled source, missing referenced file, stale WAV data size, wrong format, and evidence-collection privacy/summary coverage. Extracted the duplicate repository-root resolver used by version and release-workflow tests.
- Replaced `docs/manual-test-plan.md` with a 23-row blocking gate that preserves recording tests A–H and all five safety checks while adding model download/cancellation, real native inference, inference cancellation, transcript round-trip and all exports, auto-transcription ordering, real MP3 import, reboot/single-instance, disconnected-monitor placement, installer lifecycle, and portable launch with verified Desktop Runtime absence.
- Added `docs/acceptance/{README.md,TEMPLATE.md,0.1.0-beta.1.md}`. The beta record remains entirely `NOT RUN`; no acceptance result or release authorization was invented.
- Updated release documentation, limitations, workflow release notes, and continuation guidance so the next action is to run and record the human gate before any tag.

Validation before each of the three commits: restore succeeded; Release x64 build completed with 0 warnings and 0 errors; all 109 tests passed. Direct script exercise under ignored synthetic artifacts produced verifier exit 0 for a healthy two-source fixture, exit 1 for a deliberately silent enabled source, and evidence-collector exit 0.

Not tested in this checkpoint: any real recording or model (both local stores were empty), actual recording packets, microphone/system/process capture, speaker playback, 30-minute synchronization, a real process-kill recovery run, real MP3 import, model download, native Whisper inference, real-inference cancellation, installer lifecycle/user-data survival, portable launch on a clean machine without the Desktop Runtime, the real tag-triggered publishing path, or the manual acceptance gate itself. The verifier was validated against synthetic fixtures only. No WPF smoke test was run because this checkpoint changed no application, DI, or XAML code.

## Post-checkpoint-7 full-codebase review and fixes

Status: Complete (2026-09-10)

A whole-repository review (not a diff review — the branch was level with `origin/main`) produced a set
of edge-case fixes. None touch the NAudio WASAPI capture/synchronization pipeline, the mix philosophy,
or the transcription decisions.

Medium:

- **Startup could hang on a stalled network.** The injected `HttpClient` had `Timeout.InfiniteTimeSpan`
  and the startup update check was `await`ed inside `InitializeAsync` before `uiTimer.Start()`. Now:
  `HttpClient.Timeout` is 100 s; `RunStartupUpdateCheckAsync` is fire-and-forget with its own
  exception handling; `CheckForUpdatesCoreAsync` wraps the call in a 30 s `CancellationTokenSource`
  (the body read is not covered by `HttpClient.Timeout` under `ResponseHeadersRead`); and
  `uiTimer.Start()` is in `InitializeAsync`'s `finally`.
- **`CaptureSession.StopAndFinalizeSourcesAsync` leaked recorders/WAV writers if the stop was
  cancelled.** Teardown (`CompleteTo` + `Writer.Dispose` + `DisposeAsync`) moved into a `finally`.
- **Recovery retried an unmixable folder on every launch.** A re-mix failure other than "no usable
  audio" now marks the recording `Error` and deletes any partial `mix.wav`.
- **Clipboard copy could crash the app.** `WpfClipboardService.SetText` retries `CLIPBRD_E_CANT_OPEN`
  (up to ~0.5 s) then throws a friendly `InvalidOperationException`; `CopyTranscript`,
  `CopyPlainText`, and `CopyDiagnostics` catch it and show a message.

Low / polish:

- Per-model `SemaphoreSlim` gate around `WhisperModelManager` download/delete so a second download of
  the same model cannot delete the first's `.part`.
- `SelectRecordingAsync` now sets `IsBusy` for its duration (a double-click could open two players).
- `ExportTranscriptAsync` / `SaveTranscriptAsync` catch and surface failures like the other commands.
- `JsonSettingsStore.LoadAsync` catches `UnauthorizedAccessException`.
- SRT/VTT cue text collapses embedded line breaks and neutralizes a literal `-->`.
- `WavHeaderRepair` clamps a >4 GiB corrected size to the largest block-aligned value that fits the
  32-bit field instead of writing a wrapped value.
- `RecordingImportService` cleanup in its `catch` uses a swallowing `TryDelete` so a secondary I/O
  error cannot mask the real import failure.
- `GitHubUpdateService` pages `/releases` at `per_page=100`.
- `Directory.Build.props` sets `TreatWarningsAsErrors` for `Release` so a local build matches CI.
- Playback position slider: the view relays `Thumb.DragStarted`/`DragCompleted` to
  `BeginPlaybackScrub`/`EndPlaybackScrub`, and `RefreshPlaybackValues` does not rewrite the position
  while a drag is in progress.
- `WhisperDesk.iss` adds a silent-only `[Run]` entry so an in-app (silent) update relaunches the app.
- `WhisperNativeLogBridge.DeviceDescription` uses a `volatile` backing field (written from a native
  callback thread).

Not real (checked, no change): `NAudio.Extras` `RealtimeCaptureMixer` / `CaptureMixerInput` are not
`IDisposable` in 3.1.0, so `RealtimeSourceWriter.Dispose` disposing only the `WaveFileWriter` is
correct.

New tests (6): SRT/VTT cue sanitization (theory), recovery marks `Error` on an unmixable source and
does not re-attempt, playback-scrub keeps the slider position, transcript export write-failure
surfaces an error, and transcript copy with an unavailable clipboard surfaces an error.

Validation: restore succeeded; Release x64 build 0 warnings / 0 errors (now `-warnaserror` locally);
185 tests passed. Controlled WPF startup/shutdown smoke test on the built Release exe opened a live
`WhisperDesk` window, closed via `CloseMainWindow()` with exit code 0, and today's
`whisperdesk-*.jsonl` had 0 Warning/Error/Fatal entries. Not run: real hardware capture, model
download, native inference, the authenticated update round-trip, or the installer lifecycle.

## Checkpoint 8 — speaker identification and speaker-grouped transcript view

Status: Implementation complete; consolidated manual gate NOT RUN (2026-09-11)

- Added local, offline speaker diarization via `org.k2fsa.sherpa.onnx` 1.13.8 (pyannote
  segmentation-3.0 + 3D-Speaker ERes2Net embeddings + fast clustering), run only after Whisper
  transcription of a track completes, never during capture. For a mic+computer recording only the
  computer track is diarized; the microphone track is always the single known speaker `You`.
  Imported recordings (single `mix.wav`) are always diarized.
- `SpeakerModelManager` mirrors `CudaAccelerationPackManager`'s explicit/cancellable/`.part`-staged/
  SHA-256-verified download pattern for the two speaker models (~43.5 MiB combined) under
  `%LOCALAPPDATA%\WhisperDesk\Models\speaker`. The Hugging Face segmentation-model URL is pinned to
  its commit sha (`9403a6902bb58e3d5ae8c7e77c3422de279db2e0`), not `resolve/main`.
- `TranscriptSpeaker`/`TranscriptSegment.SpeakerId` and `transcript.json` schema version 2:
  `TranscriptSpeakers.EnsureConsistent` repairs null/dangling speaker ids and creates default
  speakers so a version-1 transcript still loads (and upgrades to version 2 on its next save).
  `TranscriptSpeakers.GroupIntoTurns` is the single function that feeds the Speaker view, copy
  commands, and Text/Markdown exports so all three always agree.
- `SpeakerAssigner` attributes each Whisper segment to the diarization span with the largest
  temporal overlap (nearest-midpoint fallback if none overlaps), and the engine numbers clusters by
  order of first appearance (`computer-1`, `computer-2`, ... / `imported-1`, ...). A diarization
  failure is reported as a partial-transcript error without discarding the Whisper text.
- `TranscriptionViewModel` gained `IdentifySpeakers`/`ExpectedSpeakerCount` (persisted), speaker
  model download/removal commands (sharing a factored-out download-progress handler with the
  Whisper model download path), an `ObservableCollection<SpeakerViewModel>` (editable names) and
  `ObservableCollection<SpeakerTurnViewModel>` (read-only grouped paragraphs), and a persisted
  Speaker/Segments view toggle. `TranscriptSegmentViewModel` gained a `SpeakerId`/`SpeakerName` and
  a `SpeakerChanged` event so a per-segment reassignment rebuilds turns and search state.
- `MainWindow.xaml`: an "Identify speakers" checkbox, an Auto/2-8 speaker-count ComboBox, speaker
  model state/download/remove controls, a Segments/Speakers `RadioButton` toggle sharing one
  `ScrollViewer`, an editable speaker-name `ItemsControl` with **Add speaker**, a read-only
  paragraph `ItemsControl` bound to `Turns`, and a per-segment speaker-reassignment `ComboBox` in
  the existing Segments template. Settings gained "Identify speakers by default" and a default
  transcript view toggle. A new `BooleanNotConverter` backs the two-`RadioButton` pattern.
- `TranscriptExporter.FormatText`/`FormatMarkdown` now iterate `SpeakerTurn`s instead of raw
  segments (one paragraph per speaker turn; Markdown adds a `- Speakers:` line); SRT/VTT stay
  per-segment but the cue prefix is the speaker's name, falling back to the source enum for a
  transcript with no `Speakers` yet.
- `scripts/publish.ps1` asserts the flattened win-x64 `onnxruntime.dll`/`sherpa-onnx-c-api.dll`
  natives are present in the publish root (empirically verified: NuGet flattens the RID-native
  asset group there under `--runtime win-x64`, unlike Whisper.net's own nested `runtimes\win-x64\`
  layout). `installer/WhisperDesk.iss` needed no change (it packages the publish directory
  wholesale).
- Updated `AGENTS.md` (transcription decisions, schema version, pinned-package line, release
  target, continuation point), `Directory.Build.props` (`0.3.0-beta.1`), `docs/transcription.md`
  (new "Speaker identification" section), `docs/architecture.md`, `docs/privacy.md` (new network
  destinations), `docs/manual-test-plan.md` (new blocking rows M3/T5/T6/T7),
  `docs/acceptance/{TEMPLATE.md,0.3.0-beta.1.md}` (the new record supersedes the still-unrun
  `0.2.0-beta.1.md`), `README.md`, `docs/releasing.md`, `docs/acceptance/README.md`, and
  `CHANGELOG.md`.

Deviations from the plan, and why:
- The plan's Stage 2 test list called for "a successful fake download of two small payloads with
  matching hashes" against `SpeakerModelManager`. The pinned SHA-256 constants are the real
  production models' hashes, so no small fake payload can match them without a test-only seam that
  would weaken the production hash check. `CudaAccelerationPackManagerTests` has the identical
  limitation and, on inspection, does not attempt this case either; `SpeakerModelManagerTests`
  follows that same precedent (hash-mismatch, pre-cancelled download, delete, `IsInstalled`
  transitions, and the ANSI-path guard are covered instead).
- `Encoding.Default` does not detect ANSI-incompatible paths on .NET 5+ (it is always UTF-8 there),
  so the ANSI round-trip guard uses `Marshal.StringToHGlobalAnsi`/`PtrToStringAnsi` instead — the
  same conversion LPStr marshalling itself uses — rather than the plan's literal suggestion.
- The real-model check could not click through the UI: no computer-use/UI-automation tool was
  available in this session. The production diarization classes were exercised directly instead
  (see the Checkpoint 8 section of `PROJECT_STATUS.md` for the result); the UI-driven manual rows
  remain NOT RUN rather than claimed as passed.

Validation: Release x64 build 0 warnings / 0 errors; 208 tests passed, 0 failed, 0 skipped.
Controlled WPF startup/shutdown smoke test on the Release exe: a live `WhisperDesk` window,
`CloseMainWindow()` exit code 0, zero Error/Fatal log entries. Real-model check: both speaker
models downloaded/SHA-256-verified; direct-API diarization against the owner's real ~30-minute
two-person recording produced an implausible 75 clusters on Auto but exactly 2 plausible clusters
spanning the whole file when the expected speaker count was set to 2, in about 8m56s of
single-threaded wall-clock time. Not run: the UI-driven download/transcribe/rename/export flow
(no UI-automation tool available), and the consolidated manual acceptance gate.

## Checkpoint 8b — parallel, cancellable speaker identification

Status: Implementation complete; consolidated manual gate NOT RUN (2026-09-11)

The owner tested checkpoint 8's diarization against the real recording above and confirmed two
defects from that session's log (`whisperdesk-20260911.jsonl`, 19:03-19:08): cancel was ignored for
minutes while diarization ran, and diarization used effectively one core regardless of the
configured thread count. Root cause (confirmed): `SherpaSpeakerDiarizer` called sherpa-onnx's
`OfflineSpeakerDiarization.ProcessWithCallback` once on the whole utterance; the C API documents
that the progress callback's return value is ignored, so the call cannot be aborted, and the
configured thread count only ever set ONNX Runtime intra-op threads on the small models involved,
never real parallelism.

- Rewrote `SherpaSpeakerDiarizer` around chunk-parallel diarization with global re-clustering, per
  the owner-approved plan: new `AudioChunker` (pure/testable) splits audio into 180 s windows (a
  trailing remainder under 60 s joins the previous chunk); chunks are diarized concurrently via
  `Parallel.ForEachAsync` with one native `OfflineSpeakerDiarization` + `SpeakerEmbeddingExtractor`
  pair per worker (`NumThreads = 1` each, never shared across threads); one L2-normalized embedding
  is computed per `(chunk, local speaker)` (concatenating that speaker's longest spans first, capped
  at 30 s); new `SpeakerClusterer` (pure/testable) re-clusters all embeddings globally with
  average-linkage agglomerative clustering on cosine distance (exact count, or Auto-mode merge while
  the closest pair is under the configured threshold); adjacent same-speaker spans across a chunk
  boundary within 0.5 s are healed into one. `SpeakerAssigner` and everything downstream is
  unchanged.
- The diarizer now checks cancellation before every chunk and every embedding, so a cancel takes
  effect within roughly one chunk's time per worker (chunk-level parallelism bounds this to one
  chunk, not the sum of all of them) instead of the whole file. New
  `CancellableSpeakerDiarization.RunAsync` races the diarize call against the cancellation token via
  `Task.WaitAsync`; `WhisperNetTranscriptionEngine` uses it so the caller returns as soon as the
  token is canceled even while the last in-flight chunk per worker keeps running. The abandoned task
  is still awaited by a background continuation (never left as an unobserved exception per AGENTS.md)
  and its outcome is logged at Warning. `TranscriptionViewModel` now tracks whether the last progress
  message was the diarization phase and shows "Transcription canceled. Speaker identification is
  finishing its current chunk in the background; its result is discarded." when relevant.
- Added Information logging for diarization start (duration, chunk count, worker count, Fixed/Auto
  mode) and finish (elapsed, local-vs-global speaker counts); checkpoint 8's diarizer logged nothing
  at all, which is why the owner's log looked like nothing was happening for four minutes.
- Added `ApplicationSettings.SpeakerMatchThreshold` (0.3-0.9) and `TranscriptionRequest.SpeakerMatchThreshold`
  (appended at the end, positional record), threaded through `ISpeakerDiarizer.DiarizeAsync`, a new
  "Speaker match sensitivity" Settings `TextBox` (Auto mode only, clamped in the ViewModel), and
  relabeled the existing thread-count setting to "Transcription / speaker-identification threads (0 =
  automatic)" since it now drives both.
- New tests: `AudioChunkerTests` (boundary/remainder rules), `SpeakerClustererTests` (exact-count,
  Auto separation/merging, span-boundary healing), `CancellableSpeakerDiarizationTests` (prompt
  return on cancel, background observation of the abandoned task, no false-positive on a
  self-cancelling diarize call), and a `TranscriptionViewModel` test using a `StubSpeakerDiarizer`
  that ignores cancellation for a simulated in-flight chunk, asserting the command returns in well
  under 2 seconds with the diarization-phase wording. `WhisperNetTranscriptionEngine` itself still
  cannot be unit-tested end to end (it needs a real Whisper model), so a small fake
  `ITranscriptionEngine` in `Fakes.cs` reproduces just its diarization-phase/cancellation piece
  against the real `CancellableSpeakerDiarization` production code.
- Updated `docs/transcription.md` (parallel design, measured threshold table and `WindowShiftRatio`
  comparison, cancellation contract, logging), `docs/architecture.md`, `docs/manual-test-plan.md`
  (new blocking row T8), `docs/acceptance/{TEMPLATE.md,0.3.0-beta.1.md}`, and `CHANGELOG.md`.

Real-file measurements (production classes, run directly against the owner's real ~30-minute
two-person recording, 6 resolved worker threads on this 20-logical-core machine):

- Fixed count 2 (the mode the owner should actually use): **3m27.2s** versus the checkpoint 8
  single-threaded baseline of **8m56s** — about 2.6x faster — same correct 2-speaker result.
- Auto-mode threshold sweep (100 local speakers before re-clustering, every run):

  | Threshold | Speakers found | Wall-clock |
  | --- | ---: | ---: |
  | 0.4 | 37 | 3m19.7s |
  | 0.5 | 23 | 3m19.9s |
  | 0.6 | 17 | 3m20.3s |
  | 0.7 | 11 | 3m20.4s |
  | 0.8 | 4 | 3m20.3s |

  None of the five tested thresholds produced the true 2 speakers. `0.8` (4 speakers) is closest and
  is the new default — reported plainly as a real, unresolved limitation, not a fix. An explicit
  speaker count remains the more reliable choice whenever it is known.
- `WindowShiftRatio` 0.25 at threshold 0.8: 1m29.4s (about 2.2x faster than 0.1's 3m20.3s) but 5
  speakers instead of 4, failing the "same speaker count" bar for adopting it; kept at sherpa's
  default 0.1.
- Cancel latency: canceling ~20s into a Fixed(2) run, `CancellableSpeakerDiarization.RunAsync`
  returned control in about **3 ms** — down from the roughly 4-minute wait in the owner's original
  report.

Deviations from the plan, and why:
- None of the five specified thresholds (0.4-0.8) produced exactly 2 speakers on the owner's file, so
  the plan's "middle of the range that yields 2" instruction did not apply; per the plan's own
  fallback, the closest value (0.8, 4 speakers) was kept as the default and the finding is reported
  plainly rather than picked arbitrarily.
- A harness run's own 30 s tail wait (added only to observe the abandoned chunk's background log
  line for this report) was shorter than a single chunk's real processing time (roughly two minutes),
  so that specific log line was not captured in the harness output; the underlying
  observe-in-the-background contract is deterministically covered by
  `CancellableSpeakerDiarizationTests` instead, and does not affect the measured ~3 ms cancel
  latency, which was captured directly.

Validation: Release x64 build 0 warnings / 0 errors; 225 tests passed, 0 failed, 0 skipped (17 new).
Controlled WPF startup/shutdown smoke test on the Release exe: a live `WhisperDesk` window,
`CloseMainWindow()` exited cleanly, and the day's log had zero Error/Fatal entries across the new
lines the smoke test produced. Not run: the UI-driven cancel-during-diarization flow (manual row
T8) and the consolidated manual acceptance gate.

## Transcript follows playback (2026-12-05)

Highlight of the playing paragraph/segment, follow-scroll with a "Back to playing" button, and a test
that playback is not blocked while a transcription runs. Details, the design, and the validation
numbers are in `PROJECT_STATUS.md` ("Transcript follows playback, and a scroll-jump investigation").

- Playing-row state lives in `TranscriptionViewModel` (`UpdatePlaybackPosition`, `PlayingRowChanged`,
  `IsFollowingPlayback`, `IsBackToPlayingVisible`, `ResumeFollowingCommand`, `PauseFollowing`);
  `MainWindow.xaml.cs` holds only scroll plumbing and input detection.
- The reported "glitches back to the top while scrolling during playback" was **not reproduced**:
  `TranscriptScrollTests` (real window, off-screen) shows no backward jump, so the root cause is
  **unconfirmed**. A Debug-level scroll trace was added (`WHISPERDESK_LOG_LEVEL=Debug`) for the owner
  to capture it; manual row T12 covers it. Do not record this as fixed.
- Validation: Release x64 build 0 warnings; 503 tests passed, 0 failed, 0 skipped; WPF startup/shutdown
  smoke test clean. Manual row T12 NOT RUN.
