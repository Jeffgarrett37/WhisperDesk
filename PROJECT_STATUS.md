# WhisperDesk Project Status

Status date: 2026-09-09

Current implementation commit at handoff preparation: `ea8ca98` (`feat: stabilize transcript experience groundwork`)

Branch: `main`

Remote: `https://github.com/Jeffgarrett37/WhisperDesk` (private)

The documentation-only handoff commit that contains this file will be newer than `ea8ca98`; use `git rev-parse HEAD` for the exact checked-out HEAD.

## Overall product goal

Deliver a polished, self-contained, installable x64 Windows desktop application that reliably records a selected microphone plus no computer audio, a selected output endpoint, or one application process tree; preserves synchronized source tracks; plays completed recordings; and optionally transcribes them locally after recording with editable/exportable transcripts. The first release must be a prerelease unless real hardware and full manual acceptance testing are completed.

## Architecture and technology stack

- C# and .NET 10 LTS; local SDK is `.dotnet\dotnet.exe` version 10.0.401.
- WPF targeting `net10.0-windows10.0.19041.0`, x64, with CommunityToolkit.Mvvm.
- NAudio 3.1.0 and NAudio.Extras 3.1.0 for capture, resampling, mixing, playback, and import.
- Whisper.net 1.9.1 and `Whisper.net.Runtime` 1.9.1 for local CPU inference.
- `Microsoft.Extensions.Hosting` dependency injection and Serilog JSON file logging.
- xUnit tests targeting the Windows TFM without requiring physical audio hardware.

Projects:

- `src/WhisperDesk.Core`: states, models, settings, storage.
- `src/WhisperDesk.Audio`: capture, synchronized writing/mixing, playback, endpoint/process discovery, import.
- `src/WhisperDesk.Transcription`: models, downloader, preprocessing, inference, transcript repository/merge/export.
- `src/WhisperDesk.App`: WPF views, ViewModels, converters, desktop-specific adapters.
- `tests/WhisperDesk.Tests`: deterministic unit/integration-style tests without hardware/model downloads.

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

### Stabilized checkpoint-2 groundwork

- Corrected a critical `.gitignore` scope bug that had hidden legitimate `src/**/Models` files on Windows; all model/domain source files are now tracked.
- Added transcript segment ViewModels and commands for seek, edit-save, search navigation, timestamped/plain copy, and export.
- Added TXT, Markdown, SRT, VTT, and structured JSON formatting/export with tests.
- Added managed WAV/MP3 import backend that copies the source and builds a 48 kHz stereo float playback WAV. WAV import is tested.
- Added storage rename/delete operations with a root-boundary safety check and desktop dialog/clipboard adapters.
- Registered the new services so the application starts cleanly.
- Commit `ea8ca98`.

## What currently works

- Active microphone and render endpoint enumeration; visible-window process enumeration.
- Microphone-only, all-system-loopback, process-tree-loopback, and simultaneous source setup paths.
- Explicit `Idle`, `Preparing`, `Recording`, `Stopping`, `Completed`, `Error` state machine.
- Wall-clock-paced, bounded, incremental 48 kHz stereo float source writers with silence padding and matching stop frame counts.
- Source-preserving `mic.wav`/`computer.wav`, conservative streamed `mix.wav`, metadata, local logs, settings, history, and asynchronous playback/seek.
- Post-stop model selection, user-triggered download/removal, language selection, transcription, cancellation, persisted transcript status.
- Backend transcript edit/save/search/seek/copy/export operations and backend recording rename/delete/import operations compile and are registered.

## What has actually been tested

- Environment: Windows NT 10.0 build 26200, x64; .NET SDK 10.0.401.
- Latest Release x64 solution build: 0 warnings, 0 errors.
- Latest test run: 26 passed, 0 failed, 0 skipped.
- Tests cover state transitions; storage/settings; format conversion; a deterministic 60-second separated timeline; conservative mixing; transcript schema/serialization/corruption; merge ordering/overlap/missing sources; model state; preprocessing/source preservation/cancellation; all transcript export formats; and managed WAV import.
- Controlled WPF smoke test after service registration: process remained alive, created a `WhisperDesk` main window, enumerated one real capture endpoint, one render endpoint, and nine visible applications, then closed cleanly with no logged exception. The log reported informational version `0.1.0-beta.1+ea8ca98…`.

Not tested: actual recording packets, microphone capture, system/process audio capture, long synchronization, playback through speakers, MP3 import, model download, native Whisper inference, transcription cancellation during real inference, or any installer/release behavior.

## Known bugs and limitations

- Checkpoint 2 is not complete: the new transcript viewer/search/edit/copy/export commands are not yet surfaced in XAML, and recording rename/delete/import/library search/sort are not wired into `MainWindowViewModel`/UI.
- The current completed-recording UI only shows the checkpoint-1 transcription controls and transcript summary.
- MP3 decoding is implemented through NAudio `AudioFileReader` but has no automated fixture/test yet.
- No Whisper model was downloaded; native inference and actual model progress are unvalidated. Download progress may honestly remain indeterminate when the response stream exposes no total length.
- Real hardware capture and long-duration synchronization are not tested in this environment. Do not claim they pass.
- A hard crash can leave an unfinished RIFF header; automatic repair/recovery discovery is not yet implemented.
- The About/settings/diagnostics screens, application icon, installer, packaging scripts, GitHub workflows, and release tag/assets do not exist yet.
- Startup logging now uses `AssemblyInformationalVersion`, so prerelease text and source revision are retained.
- Current Whisper.net documentation should be rechecked for Windows 10 CPU-runtime support during release validation; recording itself targets Windows 10 build 19041+.

## Current work in progress

Checkpoint 2 was interrupted for handoff after backend groundwork. Stable code exists in:

- `src/WhisperDesk.Transcription/TranscriptExporter.cs`
- `src/WhisperDesk.Audio/Import/RecordingImportService.cs`
- `src/WhisperDesk.App/ViewModels/TranscriptSegmentViewModel.cs`
- `src/WhisperDesk.App/ViewModels/TranscriptionViewModel.cs`
- `src/WhisperDesk.App/Services/`
- `src/WhisperDesk.Core/Storage/RecordingStorage.cs`

Do not treat checkpoint 2 as done. The code intentionally has no half-wired XAML controls and the existing application remains launchable.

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

## Exact next milestone

Complete **Checkpoint 2 — Transcript Experience** before starting checkpoint 3.

## Recommended next steps

1. Wire the existing `TranscriptionViewModel.Segments`, search/navigation, save, copy, and export commands into the completed-recording XAML. Timestamp buttons must call `SeekSegmentCommand`; transcript text boxes must bind two-way.
2. Add `MainWindowViewModel` coordination and XAML for recording name/rename, confirmed delete, WAV/MP3 import, library name search, newest/oldest sort, and transcription-status display.
3. On imported recordings, pass the managed import path as `TranscriptSource.Imported`; the current transcription ViewModel already resolves this.
4. Add storage rename/delete tests, MP3 import coverage if a tiny deterministic fixture can be generated without committing a large binary, and ViewModel tests where practical.
5. Build/test with zero warnings, run WPF startup smoke, inspect staged files, update README/changelog/architecture/`docs/CODEX_PROGRESS.md`, commit as `feat: complete transcript and recording library experience`, and push.
6. Only then continue checkpoints 3–7 from the original continuation brief: settings/reliability/polish; self-contained publish/Inno Setup; CI; release workflow; final beta validation/tag.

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
