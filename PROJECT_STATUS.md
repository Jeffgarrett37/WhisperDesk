# WhisperDesk Project Status

Status date: 2026-09-09

Current implementation commit at checkpoint-2 completion: this file is committed together with the checkpoint 2 code in the same commit (`feat: complete transcript and recording library experience`); use `git rev-parse HEAD` for the exact checked-out HEAD. The prior checkpoint's commit was `9a0fb73` (`docs: prepare coding agent handoff`).

Branch: `main`

Remote: `https://github.com/Jeffgarrett37/WhisperDesk` (private)

## Overall product goal

Deliver a polished, self-contained, installable x64 Windows desktop application that reliably records a selected microphone plus no computer audio, a selected output endpoint, or one application process tree; preserves synchronized source tracks; plays completed recordings; and optionally transcribes them locally after recording with editable/exportable transcripts. The first release must be a prerelease unless real hardware and full manual acceptance testing are completed.

## Architecture and technology stack

- C# and .NET 10 LTS; local SDK is `.dotnet\dotnet.exe` version 10.0.401.
- WPF targeting `net10.0-windows10.0.19041.0`, x64, with CommunityToolkit.Mvvm.
- NAudio 3.1.0 and NAudio.Extras 3.1.0 for capture, resampling, mixing, playback, and import.
- Whisper.net 1.9.1 and `Whisper.net.Runtime` 1.9.1 for local CPU inference.
- `Microsoft.Extensions.Hosting` dependency injection and Serilog JSON file logging.
- xUnit tests targeting the Windows TFM without requiring physical audio hardware or model downloads.

Projects:

- `src/WhisperDesk.Core`: states, models, settings, storage, and the pure `RecordingLibraryQuery` search/sort resolver.
- `src/WhisperDesk.Audio`: capture, synchronized writing/mixing, playback, endpoint/process discovery, import.
- `src/WhisperDesk.Transcription`: models, downloader, preprocessing, inference, transcript repository/merge/export, and the lightweight `TryGetStatusAsync` header probe.
- `src/WhisperDesk.App`: WPF views, ViewModels, converters, desktop-specific adapters.
- `tests/WhisperDesk.Tests`: deterministic unit/integration-style tests without hardware/model downloads. References `WhisperDesk.App` (`UseWPF`) so ViewModels are covered directly against in-memory fakes.

Per-user data root is `%LOCALAPPDATA%\WhisperDesk` with `Recordings`, `Models`, and `Logs` subdirectories. Each completed recording folder contains source WAVs where enabled, `mix.wav`, `recording.json`, and optionally `transcript.json`.

## Completed milestones

### Checkpoint 0 — repository and version foundation

- Audited and preserved Phase 1A.
- Initialized Git on `main`, created/pushed the private GitHub repository, added hygiene/docs, and established canonical version `0.1.0-beta.1` in `Directory.Build.props`.
- Commit `90bfb80`.

### Checkpoint 1 — local post-recording transcription

- Added `WhisperDesk.Transcription` with verified stable Whisper.net 1.9.1 APIs and CPU runtime.
- Added explicit model catalog/download/delete, non-destructive preprocessing, sequential source inference, source labeling, timestamp merge, cancellation, partial-result handling, transcript persistence, UI model/transcribe controls, and tests.
- Commit `7622cdf`.

### Checkpoint 2 — transcript and recording library experience

Status: Complete (2026-09-09)

- Wired the existing transcript segment list into `MainWindow.xaml`: click-to-seek timestamps, two-way segment editing with save, search with next/previous navigation and match highlighting, timestamped/plain copy, and export-format selection.
- Wired recording rename (inline text box) and confirmed delete (dialog-gated, releases the playback handle first) into `MainWindowViewModel` and the completed-recording view.
- Wired managed WAV/MP3 import into `MainWindowViewModel` and an `Import audio…` sidebar button.
- Added recording-library search (by name) and newest/oldest sorting via a pure `RecordingLibraryQuery` resolver in Core, plus a persisted `LibrarySortOrder` setting.
- Added a per-recording transcription-status label in the sidebar via a cheap header-only `TryGetStatusAsync` read.
- Extended `WhisperDesk.Tests` with a `WhisperDesk.App` project reference so `MainWindowViewModel`/`TranscriptionViewModel` are tested directly, plus broadened storage/import/repository coverage.
- Full details and validation numbers are in `docs/CODEX_PROGRESS.md`.
- Commit: see this checkpoint's commit (`feat: complete transcript and recording library experience`).

### Post-checkpoint-2 review and fixes

A high-effort multi-agent code review of the checkpoint 2 commit found and (after independent verification) fixed 10 issues the same day: a cross-recording transcript-save race, a delete-while-transcribing race, selection/new-recording races during in-progress commands, an uncaught-exception path in the transcript-status probe that could disable live UI polling, a trim mismatch that hid whitespace-only edits from the "edited" indicator, a rename that could desync on a failed save, sequential (now concurrent) status probing, a full-collection-rebuild-per-keystroke UI cost, and dead code around the library-refresh pattern. 11 new regression tests were added. Details and the fix-by-fix mapping are in `docs/CODEX_PROGRESS.md`.

## What currently works

- Active microphone and render endpoint enumeration; visible-window process enumeration.
- Microphone-only, all-system-loopback, process-tree-loopback, and simultaneous source setup paths.
- Explicit `Idle`, `Preparing`, `Recording`, `Stopping`, `Completed`, `Error` state machine.
- Wall-clock-paced, bounded, incremental 48 kHz stereo float source writers with silence padding and matching stop frame counts.
- Source-preserving `mic.wav`/`computer.wav`, conservative streamed `mix.wav`, metadata, local logs, settings, history, and asynchronous playback/seek.
- Post-stop model selection, user-triggered download/removal, language selection, transcription, cancellation, persisted transcript status.
- Transcript viewer: click-to-seek, in-place editing with save, search/navigate, copy (timestamped/plain), and export to Text/Markdown/SRT/VTT/JSON — all wired into the WPF UI.
- Recording library: name search, newest/oldest sort, per-recording transcription-status label, rename, confirmed delete, and WAV/MP3 import — all wired into the WPF UI.

## What has actually been tested

- Environment: Windows NT 10.0 build 26200, x64; .NET SDK 10.0.401.
- Latest Release x64 solution build: 0 warnings, 0 errors.
- Latest test run: 60 passed, 0 failed, 0 skipped (up from 26 at the start of this checkpoint).
- Tests cover state transitions; storage/settings; format conversion; a deterministic 60-second separated timeline; conservative mixing; transcript schema/serialization/corruption/status-probe; merge ordering/overlap/missing sources; model state; preprocessing/source preservation/cancellation; all transcript export formats; managed WAV import (including resampling, downmixing, unsupported/missing input, corrupt-file error handling, and byte-identical original preservation); recording rename/delete (including the root-boundary safety check); library search/sort; and `TranscriptionViewModel`/`MainWindowViewModel` behavior (search, edit/save, copy, export, seek, rename, delete, import, transcript-status propagation) against in-memory fakes.
- Controlled WPF smoke test (this checkpoint, after the .NET runtime was installed on this machine): the process stayed alive, created a live `WhisperDesk` main window, enumerated one real capture endpoint, one render endpoint, and eight visible applications, logged no error/exception/fatal entries, and closed cleanly via `CloseMainWindow()` within the timeout.

Not tested: actual recording packets, microphone capture, system/process audio capture, long synchronization, playback through speakers, MP3 import (see Known bugs — no encoder is available in the pinned NAudio 3.1.0 build to generate a test fixture), model download, native Whisper inference, transcription cancellation during real inference, or any installer/release behavior.

## Known bugs and limitations

- MP3 import is implemented (`RecordingImportService` decodes through NAudio's `AudioFileReader`, which uses Media Foundation) but has no automated test. NAudio 3.1.0 as pinned in `Directory.Packages.props` does not include `MediaFoundationEncoder`/`MediaFoundationApi` (confirmed by inspecting its XML docs and DLL contents), so no encoder was available to generate a deterministic MP3 fixture at test time without committing a binary or adding an unapproved package dependency.
- No Whisper model was downloaded; native inference and actual model progress are unvalidated. Download progress may honestly remain indeterminate when the response stream exposes no total length.
- Real hardware capture and long-duration synchronization are not tested in this environment. Do not claim they pass.
- A hard crash can leave an unfinished RIFF header; automatic repair/recovery discovery is not yet implemented.
- The About/settings/diagnostics screens, application icon, installer, packaging scripts, GitHub workflows, and release tag/assets do not exist yet.
- Startup logging uses `AssemblyInformationalVersion`, so prerelease text and source revision are retained.
- Current Whisper.net documentation should be rechecked for Windows 10 CPU-runtime support during release validation; recording itself targets Windows 10 build 19041+.
- Running the built app requires the .NET 10 Desktop Runtime to be installed on the machine (the build is framework-dependent, not self-contained); this was needed once in this environment before the WPF smoke test would launch.

## Important technical decisions and rationale

- Shared wall-clock pacing is used instead of appending capture callbacks or trusting every driver QPC timestamp; loopback silence otherwise collapses timelines and driver timestamps can be inconsistent.
- Both source WAVs use one 48 kHz stereo float timeline for straightforward alignment/playback and later independent transcription.
- Buffers are bounded and WAVs are written/flushed incrementally so memory does not scale with recording length and prior data is recoverable.
- Whisper never competes with capture. The engine checks recording state before loading the model.
- Original source WAVs are immutable during transcription. Temporary 16 kHz mono PCM files are disposable preprocessing products.
- Microphone and computer tracks are transcribed sequentially, not concurrently, to control CPU/RAM pressure.
- Segment overlap and original generated text are preserved for later editing/auditability.
- Imported files are copied into managed recording storage; user originals are never overwritten.
- Version is centralized in MSBuild and the project remains beta because hardware/manual validation is incomplete.
- `RecordingLibraryQuery` lives in `WhisperDesk.Core` (no WPF/NAudio dependency) so search/sort logic is testable the same way as `DeviceSelectionResolver`, and `MainWindowViewModel` re-applies it in memory instead of re-reading the recordings directory on every keystroke.
- `ITranscriptRepository.TryGetStatusAsync` reads only `schemaVersion`/`status` via `JsonDocument` so the recording library can show a status label for every row without deserializing every transcript's full segment list.
- Deleting a recording first calls the now-public `IPlaybackService.CloseAsync()` so an open `mix.wav` playback handle cannot block the delete with a sharing violation.

## Exact next milestone

Checkpoint 2 is complete. Continue with checkpoints 3–7 from the original continuation brief: settings/reliability/polish; self-contained publish/Inno Setup; CI; release workflow; final beta validation/tag. Read `docs/CODEX_PROGRESS.md` for the full checkpoint 2 record before starting checkpoint 3.

## Build, run, and test commands

From `C:\Users\jeffg\Documents\Codex\WhisperDesk`:

```powershell
.\.dotnet\dotnet.exe restore WhisperDesk.sln --property:Platform=x64
.\.dotnet\dotnet.exe build WhisperDesk.sln --configuration Release --no-restore --property:Platform=x64 --verbosity:minimal
.\.dotnet\dotnet.exe test WhisperDesk.sln --configuration Release --no-build --no-restore --property:Platform=x64 --verbosity:minimal
.\.dotnet\dotnet.exe run --project .\src\WhisperDesk.App\WhisperDesk.App.csproj --configuration Release --property:Platform=x64
```

Git in the Codex sandbox:

```powershell
git -c safe.directory=C:/Users/jeffg/Documents/Codex/WhisperDesk status
git -c safe.directory=C:/Users/jeffg/Documents/Codex/WhisperDesk log --oneline --decorate -10
```

Manual hardware acceptance steps are in `docs/manual-test-plan.md`; architecture and transcription decisions are in `docs/architecture.md`, `docs/audio-capture.md`, and `docs/transcription.md`.
