# WhisperDesk Project Status

Status date: 2026-12-09

Checkpoint 10 is implementation-complete for `0.5.0-beta.1`: silence-gated transcription and hallucination cleanup, on top of checkpoint 9 (`0.4.0-beta.1`: recording tags and a universal library search across recording names and transcript text), checkpoints 8 and 8b (`0.3.0-beta.1`: local sherpa-onnx speaker identification and a speaker-grouped transcript view, made chunk-parallel and promptly cancellable), and checkpoint 7 (`0.2.0-beta.1`: local GPU acceleration, authenticated in-app updates, and an expanded model manager). The owner explicitly authorized all five checkpoints ahead of the unrun `0.1.0-beta.1` gate. `0.5.1-beta.1` adds the capture fold-down for devices wider than stereo (see the post-checkpoint-10 fix section below). `0.6.0-beta.1` follows it with transcript editing in the reading view, find/replace, the speech-region packing speedup, and the `1` option in the speaker-count dropdown (all in the post-checkpoint-10 sections below). The consolidated gate (`docs/acceptance/0.5.1-beta.1.md`, superseding `0.5.0-beta.1.md`, adding row S6) has not been run; the owner waived it on 2026-11-11 and authorized the `v0.5.0-beta.1`, `v0.5.1-beta.1`, and `v0.6.0-beta.1` tags on those terms, so all three tags exist with the gate unrun. Use `git rev-parse HEAD` for the exact checked-out HEAD.

**`0.8.0-beta.1` (2026-12-09) is the current release.** The owner asked for it on 2026-12-09 with the
gate unrun; it adds Test Mic, the microphone fallback, the tag manager and the installed-only model
list (see "Test Mic, microphone fallback..." below), with rows S11, T13, L4 and R7 NOT RUN. Release workflow run 48365258055 published it; the `SHA256SUMS.txt`
hashes match the digests GitHub stores for the installer (70,126,036 bytes) and portable ZIP
(113,102,004 bytes). Nothing was installed or launched from it.

**`0.7.0-beta.1` (2026-12-08) was the previous release.** The owner authorized it with the gate unrun,
the same terms as the earlier tags; it ships the UI redesign below and close-to-tray (see "Close to
the system tray"), with manual rows R1-R12 and D3-D5 NOT RUN. Release workflow run 48176425726
published it on its second attempt (the first failed only on the flaky `CaptureSourceSwitchTests`,
fixed below); the `SHA256SUMS.txt` hashes match the digests GitHub stores for the installer
(70,114,171 bytes) and portable ZIP (113,093,332 bytes). Nothing was installed or launched from it.
The repository was made **public** by the owner on 2026-12-08. The in-app updater still requires a
saved GitHub token even though the releases feed is now public.

`CaptureSourceSwitchTests` failed intermittently on CI (5 times, 4 different tests): the tests assumed
the test pump kept pace with wall time, but a stalled pump on a busy runner shifts where audio lands in
the file. The tests now wait for outcomes (with a 10 s timeout), measure tone and silence windows from
`FramesWritten` recorded at each event, and run in a non-parallel collection. No production code
changed. Locally: 20/20 runs of the class passed, and 6/6 with every core loaded.

**The UI redesign is code-complete and released in `0.7.0-beta.1`.** It came after
`v0.6.0-beta.1`: the restyle (`docs/redesign-theme-plan.md`, 2026-12-01) and the mock-fidelity
rebuild (`docs/redesign-mock-fidelity-plan.md`, stages A-E, 2026-12-08, through `2e533b8`), which
also added idle input meters, a waveform player with ±15 s, pitch-preserving playback speed,
"view original", per-speaker split and "identify speakers again". Manual rows R1-R12 are NOT RUN.
See "UI redesign" below.

Branch: `main`

Remote: `https://github.com/Jeffgarrett37/WhisperDesk` (public since 2026-12-08)

## Overall product goal

Deliver a polished, self-contained, installable x64 Windows desktop application that reliably records a selected microphone plus no computer audio, a selected output endpoint, or one application process tree; preserves synchronized source tracks; plays completed recordings; and optionally transcribes them locally after recording with editable/exportable transcripts. The first release must be a prerelease unless real hardware and full manual acceptance testing are completed.

## Architecture and technology stack

- C# and .NET 10 LTS; local SDK is `.dotnet\dotnet.exe` version 10.0.401.
- WPF targeting `net10.0-windows10.0.19041.0`, x64, with CommunityToolkit.Mvvm.
- NAudio 3.1.0 and NAudio.Extras 3.1.0 for capture, resampling, mixing, playback, and import.
- Whisper.net 1.9.1 with bundled CPU and Vulkan runtimes; an optional pinned CUDA 13 native pack is downloaded into per-user application data.
- `Microsoft.Extensions.Hosting` dependency injection and Serilog JSON file logging.
- xUnit tests targeting the Windows TFM without requiring physical audio hardware or model downloads.

Projects:

- `src/WhisperDesk.Core`: states, models, settings, storage, and the pure `RecordingLibraryQuery` search/sort resolver.
- `src/WhisperDesk.Audio`: capture, synchronized writing/mixing, playback, endpoint/process discovery, import.
- `src/WhisperDesk.Transcription`: models, downloader, preprocessing, inference, transcript repository/merge/export, and the lightweight `TryGetStatusAsync` header probe.
- `src/WhisperDesk.Update`: SemVer release selection, DPAPI-protected GitHub credentials, authenticated release assets, SHA-256 verification, and installer launch.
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

### Checkpoint 3 — settings, reliability, and polish

Status: Complete (2026-09-09)

- **Reliability**: automatic crash recovery. `IRecordingStorage.GetInterruptedAsync` finds recordings left in `Preparing`/`Recording`/`Stopping`; `WavHeaderRepair` does a pure byte-level RIFF fixup; `RecordingRecoveryService` repairs the source WAVs, regenerates `mix.wav` by reusing `SynchronizedMixWriter`, and finalizes metadata with `Recovered = true` (or `State = Error` when no usable audio exists). Runs at startup before the library loads, gated on a setting, guarded so it can never abort startup. Recovered rows show a **Recovered** chip plus a header notice.
- **Settings**: a fourth pane in the single-window shell (no new `Window`) — default model/language, auto-transcribe-after-recording (the previously dead setting, now wired), default sort, default export format, crash-recovery toggle, storage-folder shortcuts, **Copy diagnostics**, and About. Folder opening moved into `IDesktopDialogService`.
- **Polish**: generated application icon (reproducible `tools/WhisperDesk.IconGenerator`), PerMonitorV2 DPI manifest, single-instance guard, keyboard shortcuts (`Ctrl+R/S/P/N/I`, `F1`), remembered window position/maximized state clamped to the visible virtual screen, `CheckBox`/`ToolTip`/`ScrollBar` styles, and `AutomationProperties.Name`/tooltips on the primary controls.
- Full details and the fix-by-fix mapping are in `docs/CODEX_PROGRESS.md`.

### Checkpoint 4 — packaging, installer, and CI

Status: Complete (2026-09-09)

- Added a self-contained `win-x64` publish script with payload assertions and a portable ZIP.
- Added a fixed-identity, per-user/no-elevation Inno Setup installer that never removes `%LOCALAPPDATA%\WhisperDesk` user data.
- Added version-source and installer-safety tests plus GitHub Actions CI for warning-as-error Release x64 build, tests, and packaging validation on every run; non-PR runs upload the distribution artifacts.
- GitHub Actions run [34431492668](https://github.com/Jeffgarrett37/WhisperDesk/actions/runs/34431492668) completed successfully after the packaging hardening: both `build-test` and `package` were green and uploaded their artifacts.

### Checkpoint 5 — release automation

Status: Complete (2026-09-10)

- Added a `v*` tag-triggered GitHub Actions workflow that validates the tag against `Directory.Build.props`, performs its own warning-as-error Release x64 build and full test run, builds the portable ZIP and installer, generates `SHA256SUMS.txt`, and auto-publishes a GitHub Release. Versions with a prerelease suffix publish as prereleases.
- Manual workflow dispatch uses the same build/test/package path but is structurally prevented from creating a release.
- Authorized dry run [34472993494](https://github.com/Jeffgarrett37/WhisperDesk/actions/runs/34472993494) completed successfully with 0 warnings, 0 errors, and all 100 tests passing. Its downloaded ZIP and installer matched the uploaded checksum manifest. No GitHub release or local/remote tag was created.
- Post-checkpoint review hardened the publishing guard to require both a tag-push event and a `refs/tags/v` ref, added regression coverage for that conjunction and for the mandatory pre-package test step, and made checksum-manifest self-exclusion explicitly case-insensitive for Windows.

### Checkpoint 6 — beta acceptance-gate readiness

Status: Complete (2026-09-10)

- Added a Windows PowerShell 5.1 recording verifier that checks metadata, referenced files, canonical WAV format, header integrity, synchronized durations, metadata duration, and peak/RMS levels. Its C# fast path streams large WAVs; its deterministic fallback labels measurements as estimates.
- Added a privacy-limited evidence collector for environment details, per-recording metadata/verifier output, Error/Fatal log fields, and model filenames/sizes. Evidence defaults to the ignored `artifacts/acceptance/` tree and never copies audio or transcript text.
- Replaced the old Phase 1A checklist with an objective, blocking beta gate covering recording modes, disruption/recovery, model lifecycle, native inference/cancellation, transcript round-trip/exports, auto-transcription, real MP3 import, desktop behavior, installer lifecycle, and clean-machine portable launch.
- Added the unfilled `docs/acceptance/0.1.0-beta.1.md` record and release instructions that prohibit tagging while a blocking row is `FAIL` or `NOT RUN`.

### Checkpoint 7 — acceleration, model manager, and in-app updates

Status: Implementation complete; consolidated manual gate NOT RUN (2026-09-10)

- Bundled the Whisper.net Vulkan runtime alongside CPU, added startup-once Auto/CUDA/Vulkan/CPU selection, device index, Flash Attention, and an auto thread heuristic. Native logging is attached only around factory creation and filters to backend/device lines.
- Added the optional pinned-SHA CUDA 13 pack manager with allowlisted extraction, traversal/duplicate rejection, atomic installation, cancellation, and removal.
- Expanded the model manager with Large v3 Turbo and verified Q5_0 variants, per-row sizes/state/actions, recommendation badges, and independent download cancellation while preserving Small.en as the serialized default.
- Added the Windows-only `WhisperDesk.Update` project: SemVer 2.0.0 prerelease ordering, DPAPI token storage, authenticated private GitHub Releases queries, token-gated asset downloads, two-stage SHA-256 verification, and silent installer handoff. Automatic startup checks remain off by default.
- Added `AppMutex=WhisperDesk.SingleInstance.v1`, updater/credential/settings tests, and the consolidated unfilled `docs/acceptance/0.2.0-beta.1.md` gate record.

### Post-checkpoint-7 full-codebase review fixes (2026-09-10)

A whole-repository review found and fixed a set of edge-case reliability issues, none in the core
record/mix/transcribe path:

- **Startup can no longer freeze on a stalled network.** `HttpClient` now has a finite (100 s)
  timeout, the startup update check runs off the initialization critical path and bounds itself with
  a 30 s `CancellationTokenSource`, and `uiTimer.Start()` moved into `finally` so a failure anywhere
  in `InitializeAsync` can never leave the UI without live values.
- **Stop-during-cancellation no longer leaks capture handles.** `CaptureSession.StopAndFinalizeSourcesAsync`
  disposes every source writer/recorder in a `finally`, so a cancelled stop still closes the WAV
  handles and finalizes headers instead of leaking them.
- **Recovery no longer loops forever on an unmixable folder.** A re-mix failure that is not "no usable
  audio" now marks the recording `Error` (was left in an interrupted state and retried every launch).
- **Clipboard copy is resilient.** `WpfClipboardService` retries `CLIPBRD_E_CANT_OPEN` and the three
  copy commands surface a message instead of crashing to the unhandled-exception dialog.
- Smaller fixes: per-model download/delete gate in `WhisperModelManager`; `SelectRecordingAsync`
  `IsBusy` guard; `ExportTranscript`/`SaveTranscript` now catch and report; `JsonSettingsStore`
  catches `UnauthorizedAccessException`; SRT/VTT cue text strips embedded line breaks and `-->`;
  `WavHeaderRepair` clamps a >4 GiB size instead of writing a wrapped one; media-import cleanup no
  longer masks the real failure; `/releases` is paged at 100; a `Release` build now fails on warnings
  locally (`TreatWarningsAsErrors`); playback slider no longer fights the UI timer while dragging; the
  installer relaunches the app after a silent (in-app) update.
- Validation: Release x64 build 0 warnings / 0 errors; 185 tests pass (6 added); controlled
  startup/shutdown smoke test opened a live `WhisperDesk` window, closed with exit code 0, and
  produced 0 Warning/Error/Fatal log entries.

### Checkpoint 8 — speaker identification and speaker-grouped transcript view

Status: Implementation complete; consolidated manual gate NOT RUN (2026-09-11)

- Added local, offline speaker diarization: `org.k2fsa.sherpa.onnx` 1.13.8 (pyannote segmentation-3.0
  for speaker-change detection, 3D-Speaker ERes2Net embeddings, fast clustering). Runs only after
  Whisper transcription of a track completes, never during capture. For a mic + computer recording
  only the computer track is diarized; the microphone track is always the single known speaker
  `You`. Imported recordings (single `mix.wav`) are always diarized.
- Added `SpeakerModelManager`, mirroring `CudaAccelerationPackManager`'s explicit/cancellable/
  `.part`-staged/SHA-256-verified download pattern for the two speaker models (~43.5 MiB combined)
  under `%LOCALAPPDATA%\WhisperDesk\Models\speaker`. The Hugging Face segmentation model URL is
  pinned to its commit sha rather than `resolve/main`.
- Added `TranscriptSpeaker`/`TranscriptSegment.SpeakerId`, `transcript.json` schema version 2 (a
  version-1 file still loads; `TranscriptSpeakers.EnsureConsistent` assigns default speakers and the
  file upgrades to version 2 on its next save), and `TranscriptSpeakers.GroupIntoTurns`, the single
  function that feeds the Speaker view, copy commands, and Text/Markdown exports so all three agree.
- Added `SpeakerAssigner` (max-overlap, then nearest-midpoint fallback) to attribute each Whisper
  segment to a diarized cluster, numbered by order of first appearance (`computer-1`, `computer-2`,
  ... / `imported-1`, ...); a diarization failure is reported as a partial-transcript error without
  discarding the Whisper text for that track.
- Added a Speaker view (editable speaker names, read-only grouped paragraphs, click-to-seek, search)
  alongside the existing Segments view, toggled by a persisted setting; the Segments view gained a
  per-segment speaker-reassignment ComboBox. SRT/VTT cues and Text/Markdown exports now show the
  speaker's name instead of the source enum.
- `transcript.json` schema, `docs/transcription.md`, `docs/architecture.md`, `docs/privacy.md`,
  `docs/manual-test-plan.md` (new blocking rows M3/T5/T6/T7), and `AGENTS.md`'s transcription
  decisions were all updated to describe what actually landed.

Validation: Release x64 build 0 warnings / 0 errors; 208 tests passed, 0 failed, 0 skipped (23 new:
speaker model/transcript schema, `SpeakerModelManager`, `SpeakerAssigner`, `TranscriptionViewModel`
speaker behavior, exporter, and settings round-trip coverage). Controlled WPF startup/shutdown smoke
test on the Release exe: a live window titled "WhisperDesk", `CloseMainWindow()` exited cleanly with
exit code 0, and `whisperdesk-20260911.jsonl` had zero Error/Fatal entries.

Real-model check: both speaker models were downloaded to and SHA-256-verified against
`%LOCALAPPDATA%\WhisperDesk\Models\speaker\` (sizes and hashes match the pinned constants). No
UI-automation tool was available in this environment, so the download/Transcribe buttons were not
clicked through the GUI; instead the production `SherpaSpeakerDiarizer`/
`AudioTranscriptionPreprocessor` classes were exercised directly against the owner's real ~30-minute
two-person imported recording. With the expected speaker count left on Auto, sherpa's default 0.5
clustering threshold badly over-segmented the file into 75 raw clusters — implausible as speaker
output. Setting the expected count to 2 (the correct value for this recording, selectable in the UI)
produced exactly 2 clusters spanning the whole recording (one dominant speaker, one much shorter),
in about 8 minutes 56 seconds of single-threaded wall-clock time for 30 minutes 12 seconds of audio.
This is a real finding, not a formality: the Auto/threshold path is unreliable on this kind of audio,
and the owner should default to an explicit speaker count when it is known. The full UI-driven flow
(checkbox, Transcribe click, Speaker view inspection, rename/save/reload/export) was **not**
exercised and is not claimed as passed; manual-test-plan rows M3/T5/T6/T7 remain NOT RUN and need a
human operator using the real UI.

### Checkpoint 8b — parallel, cancellable speaker identification

Status: Implementation complete; consolidated manual gate NOT RUN (2026-09-11)

The owner tested checkpoint 8 on the real recording above and found cancel did nothing for minutes
while speaker identification ran single-threaded. Root cause: `SherpaSpeakerDiarizer` called
sherpa-onnx's `OfflineSpeakerDiarization.ProcessWithCallback` once on the whole utterance; the C API
documents that the callback's return value is ignored, so the call cannot be aborted, and the
configured thread count only ever set ONNX Runtime intra-op threads on small models, not real
parallelism.

- Rewrote `SherpaSpeakerDiarizer` around chunk-parallel diarization with global re-clustering: new
  `AudioChunker` (pure, testable) splits the audio into 180 s windows; chunks are diarized
  concurrently via `Parallel.ForEachAsync` (one native `OfflineSpeakerDiarization` +
  `SpeakerEmbeddingExtractor` pair per worker, `NumThreads = 1` each); one L2-normalized embedding is
  computed per `(chunk, local speaker)`; new `SpeakerClusterer` (pure, testable) re-clusters all
  embeddings globally with average-linkage agglomerative clustering (exact count or an Auto-mode
  distance threshold), then heals spans across chunk boundaries.
- The diarizer checks cancellation before every chunk and every embedding, so a cancel now takes
  effect within roughly one chunk's time per worker instead of the whole file. New
  `CancellableSpeakerDiarization.RunAsync` (used by `WhisperNetTranscriptionEngine`) races the
  diarize call against the cancellation token via `Task.WaitAsync` so the engine returns
  **immediately** even while the last in-flight chunk per worker keeps running; the abandoned task
  is still awaited by a background continuation (never left unobserved) and its outcome is logged at
  Warning. The ViewModel now shows a phase-aware cancel message when the cancel arrived during
  speaker identification.
- Added `ApplicationSettings.SpeakerMatchThreshold` (0.3-0.9, default `0.6`) and a "Speaker match
  sensitivity" Settings control (Auto mode only); relabeled the existing thread-count setting to
  "Transcription / speaker-identification threads (0 = automatic)" since it now drives both.
- Added Information/Warning logging for diarization start/finish/abandoned-cancel (duration, chunk
  count, worker count, mode, elapsed, local-vs-global speaker counts); previously the diarization
  stage logged nothing at all.
- New `AudioChunkerTests`, `SpeakerClustererTests` (including span-boundary healing), and
  `CancellableSpeakerDiarizationTests` cover the new pure logic without native/model loading; a new
  `TranscriptionViewModel` test drives a `StubSpeakerDiarizer` that ignores cancellation for a
  simulated in-flight chunk and asserts the command returns in well under 2 seconds with the
  diarization-phase wording.
- Updated `docs/transcription.md` (parallel design, cancellation contract, logging, measured
  threshold table and `WindowShiftRatio` comparison), `docs/architecture.md`, `docs/manual-test-plan.md`
  (new blocking row T8), `docs/acceptance/{TEMPLATE.md,0.3.0-beta.1.md}`, and `CHANGELOG.md`.

Real-file measurements (production classes — `SherpaSpeakerDiarizer`, `CancellableSpeakerDiarization`,
`AudioTranscriptionPreprocessor` — run directly against the owner's real ~30-minute two-person
recording, recording id `3cd872c6f21746e6bf0461a21812de41`, 30:12 of audio, 6 resolved worker
threads on this 20-logical-core machine):

- **Wall-clock, fixed count 2** (the mode the owner should actually use): **3m27.2s**, versus the
  checkpoint 8 single-threaded baseline of **8m56s** for the same file — about **2.6x faster** — and
  produced the correct 2 speakers, same as before.
- **Workers used**: 6 (from `WhisperAccelerationManager.ResolveThreadCount(0, 20)`), across 10
  chunks.
- **Auto-mode threshold table** (100 local speakers before re-clustering, every run):

  | Threshold | Speakers found | Wall-clock |
  | --- | ---: | ---: |
  | 0.4 | 37 | 3m19.7s |
  | 0.5 | 23 | 3m19.9s |
  | 0.6 | 17 | 3m20.3s |
  | 0.7 | 11 | 3m20.4s |
  | 0.8 | 4 | 3m20.3s |

  None of the five tested thresholds produced the true 2 speakers; 0.8 (4 speakers) is the closest
  and is the new default. This is reported as a real, unresolved limitation — Auto mode still
  over-splits this recording, just far less than checkpoint 8's un-reclustered 75 raw clusters — and
  an explicit speaker count remains the more reliable choice whenever it is known.
- **`WindowShiftRatio`**: 0.25 finished in 1m29.4s at threshold 0.8 (about 2.2x faster than 0.1's
  3m20.3s) but changed the result to 5 speakers instead of 4, failing the "same speaker count" bar
  the plan set for adopting it; 0.1 (sherpa's default) is kept.
- **Cancel latency**: canceling ~20 s into a Fixed(2) run, `CancellableSpeakerDiarization.RunAsync`
  (the same code path `WhisperNetTranscriptionEngine` uses) returned control in about **3 ms** —
  down from the roughly 4-minute wait the owner saw before (Whisper finished, then diarization ran
  19:04:35-19:08:37 before "Transcription canceled" appeared). The abandoned in-flight chunk keeps
  running in the background as designed; its bounded, observed-exception behavior is covered
  directly by `CancellableSpeakerDiarizationTests` (a harness run's own short tail wait was too
  short to also capture that specific chunk's background completion log line, since a single chunk
  takes on the order of two minutes — this does not affect the correctness of the design or the
  measured cancel latency itself).

Validation: Release x64 build 0 warnings / 0 errors; 225 tests passed, 0 failed, 0 skipped (17 new:
`AudioChunkerTests`, `SpeakerClustererTests` including span-boundary healing,
`CancellableSpeakerDiarizationTests`, and a `TranscriptionViewModel` cancel-during-diarization test).
Controlled WPF startup/shutdown smoke test on the Release exe: a live window titled "WhisperDesk"
(confirmed via `MainWindowTitle`), `CloseMainWindow()` exited cleanly, and the new lines the smoke
test added to `whisperdesk-20260911.jsonl` were all Information level (zero Error/Fatal).

### Checkpoint 9 — recording tags and universal transcript search

Status: Implementation complete; consolidated manual gate NOT RUN (2026-09-11)

- Added `RecordingTags` (`WhisperDesk.Core.Models`, pure): free-form, multiple tags per recording,
  normalized on save (trim, collapse whitespace, drop empties, cap at 40 characters,
  case-insensitive de-duplication keeping first-seen casing and insertion order). `RecordingMetadata`
  gained a `Tags` list persisted as `"tags"` in `recording.json`; a file without the field loads with
  an empty list, and there is no separate tag registry — the vocabulary is the union of tags already
  in the library plus a small seeded suggestion list. `IRecordingStorage.SetTagsAsync` mirrors the
  existing `RenameAsync` save/revert pattern.
- Extended `RecordingLibraryQuery` with an optional any-of tag filter (`RecordingTags.ContainsAny`)
  and an optional transcript-match id set that ORs into the existing name-match text filter; existing
  three-argument callers and tests kept compiling unchanged.
- Added `TranscriptSearchIndex` (`WhisperDesk.Transcription.Search`, singleton): an in-memory
  `ImmutableDictionary` snapshot keyed by recording id, invalidated per file by a
  `(LastWriteTimeUtc, Length)` fingerprint of `transcript.json`, storing only `(segmentId, start,
  text)` per segment and matching `OrdinalIgnoreCase` substrings against the edited `Text` — never
  written to disk. It is refreshed for the whole library after `RefreshHistoryAsync` and for a single
  recording after a transcription completes or a transcript edit is saved, so new or edited text is
  searchable without a restart.
- Added the library UX: one search box (labelled to search names and transcripts) with a 250 ms
  debounce on the transcript pass; matching rows show a match count, a timestamped snippet, and open
  into the transcript view with the query already applied to the existing highlight/Prev/Next/seek
  behavior; tag filter chips under the search box narrow the list any-of (OR), with a per-tag count
  and a way to clear the selection; the completed-recording card gained a tag editor (add/remove
  chips) gated on not being busy.
- Updated `docs/architecture.md`, `docs/privacy.md`, `README.md`, `docs/manual-test-plan.md` (new
  blocking rows L1–L3), `docs/acceptance/{TEMPLATE.md pattern, 0.4.0-beta.1.md}`, `AGENTS.md`, and
  `CLAUDE.md` to describe what actually landed.

Validation: Release x64 build 0 warnings / 0 errors; 267 tests passed, 0 failed, 0 skipped (8 new,
all in `MainWindowViewModelTests`: `TagFilters_BuiltWithCounts`,
`SelectingTagChip_FiltersRecordings`, `LibrarySearch_TranscriptOnlyMatch_ShowsSearchHitAndFiltersRecordings`,
`LibrarySearch_NameOnlyMatch_HasNoSearchHit`, `OpeningTranscriptSearchHit_CarriesQueryIntoTranscriptionSearch`,
`AddTagCommand_NormalizesPersistsAndRejectsBlankOrDuplicate`, `RemoveTagCommand_PersistsAndRefreshesFilters`,
and `TranscriptChangeOnCurrentRecording_ReindexesAndUpdatesSearch`; the stage-1 `RecordingTagsTests`,
`TranscriptSearchTests`, `TranscriptSearchIndexTests`, and `RecordingStorageTests`/`RecordingLibraryQueryTests`
extensions already accounted for the earlier 259). `AcceptanceScriptTests.CollectAcceptanceEvidence_SummarizesWithoutCopyingAudio`
was extended with a fixture `recording.json` carrying `"tags": ["Secret"]` and an assertion that the
copied evidence `recording.json` never contains the string `Secret`; it passed against the existing
field-by-field copy in `scripts/collect-acceptance-evidence.ps1` without needing any script change.
Controlled WPF startup/shutdown smoke test on the Release exe (DI and XAML changed by this stage): a
live window with `MainWindowTitle` "WhisperDesk" (polled, found immediately), `CloseMainWindow()`
returned `True` and the process exited within the 15 s wait, and the 9 lines
`whisperdesk-20260911.jsonl` gained during the run were all Information level (zero Error/Fatal). No
UI-automation tool was available in this environment, so adding a tag, typing a transcript search,
and pressing Enter in the tag box through the live GUI were not exercised and are not claimed as
passed; manual-test-plan rows L1-L3 (and the still-outstanding M3/T5/T6/T7/T8) remain NOT RUN and
need a human operator using the real UI.

### Post-checkpoint-9 fixes (2026-09-12)

Three defects found after checkpoint 9 landed:

- ComboBoxes across the app (model, language, sort order, speaker count, device/application
  pickers, Settings pane) displayed the bound item's internal type/record text instead of its label
  in the closed selection box. Root cause: the `ComboBox` `ControlTemplate` in `App.xaml` omitted
  `ContentTemplateSelector="{TemplateBinding ItemTemplateSelector}"` on the selection-box content
  presenter, so the closed box fell back to `ToString()` instead of `DisplayMemberPath`/item
  template.
- The Tags box on the completed-recording card went blank after picking a suggestion and rejected
  typed text. Root cause: the same `ComboBox` template had no `PART_EditableTextBox` and no
  `IsEditable` trigger wiring the text box into the template, so an editable ComboBox had nowhere
  to show or accept text.
- Cancelling a transcription while Whisper was actively running could crash the app and, in one
  observed case, record a bogus partial transcript instead of preserving the prior one. Root cause:
  `WhisperNetTranscriptionEngine.TranscribeCoreAsync` disposed the `WhisperProcessor` synchronously
  (`using`) after a cancel, which threw "Cannot dispose while processing" while the native
  `whisper_full` call was still in flight, replacing the `OperationCanceledException`; the enclosing
  `WhisperFactory` then freed a native context still in use, crashing the process. The processor is
  now disposed with `await using`, which waits for the native call to observe the abort first.

No hardware-free unit test can cover the native `WhisperProcessor` cancel-during-inference lifecycle
(it requires a loaded model and an in-flight native call), and none was added for it. The
cancel-during-real-inference check and the ComboBox/tag-box UI checks require a human operator
exercising the live GUI and are NOT claimed as passed.

Validation: Release x64 restore/build/test rerun on 2026-09-12: build succeeded with 0 warnings
and 0 errors; test run passed 267, failed 0, skipped 0 (same 267 total as the prior run). A
controlled WPF startup/shutdown smoke test was run against the rebuilt Release exe because the
XAML template changed: the process started, a live `WhisperDesk` main window was found by polling
`MainWindowTitle`, `CloseMainWindow()` returned true and the process exited within the 15-second
wait (no forced `Stop-Process` was needed), and the process was confirmed gone afterward. The
day's log file gained 9 new lines during the run, none at `Error` or `Fatal` level. This pass did
not exercise the cancel-during-real-inference path (it requires a loaded model and an in-flight
native `whisper_full` call) or the ComboBox label/tag-box editable-text GUI behavior visually;
both remain for a human operator using the real UI, alongside the other NOT RUN manual-acceptance
rows noted above.

### Post-checkpoint-9 fix: fixed speaker count collapsed to one speaker (2026-09-12)

The owner ran a real transcription requesting exactly 2 speakers on a ~30-minute two-person
imported recording. The diarizer's log line reported "100 local -> 2 global speakers", but
`transcript.json` attributed all 507 segments to a single speaker (`imported-1`). Root cause:
`SpeakerClusterer.Cluster`'s global re-clustering was a plain average-linkage agglomerative cut at
`k=2` over the 100 chunk-local embeddings, with no notion of how much speech each side of the cut
represented. One outlier embedding — a roughly 0.3-second noise "speaker" — formed its own cluster,
so the `k=2` cut was `{all real speech}` versus `{that one outlier}`; no Whisper segment overlapped
the outlier's sliver of audio best, so the second speaker id was never assigned to any segment. The
earlier checkpoint 8b claim that "Fixed(2) produced the correct 2 speakers" counted distinct cluster
labels, not the mass (seconds of speech) behind each label, so it did not catch this failure mode.

The fix makes the global re-clustering mass-aware: each embedding is weighted by its seconds of
speech, and a cluster is substantive only if its total weight is at least `minClusterWeight =
clamp(5% of total speech seconds, 1 s, 15 s)`. For a fixed requested count, the dendrogram is cut at
the coarsest level that yields at least that many substantive clusters, non-substantive clusters are
absorbed into their nearest substantive cluster, and any extra substantive clusters are merged down
to the requested count; Auto mode keeps its existing distance-threshold stop and then applies the
same absorption step. The diarizer's "finished" log line gained a `SpeakerSeconds` array (seconds of
speech per output speaker) and now logs a Warning when fewer substantive speakers than requested
were found; `WhisperNetTranscriptionEngine` separately logs, after segment-to-speaker assignment,
how many distinct speakers actually received a segment versus the requested count. In the UI,
`TranscriptionViewModel` now counts the distinct diarized speaker ids actually present on the
generated transcript and, when that count is greater than zero but less than the requested count,
appends "Only {found} of {expected} expected speakers could be told apart." to the completion status
message. Logs never contain audio or transcript text.

Validation (2026-09-12): Release x64 solution build was 0 warnings, 0 errors; the full test suite was
275 passed, 0 failed, 0 skipped (267 before this fix, +8 new tests). A throwaway console harness
(outside the repo, referencing `WhisperDesk.Transcription` directly) ran the production
`AudioTranscriptionPreprocessor` and `SherpaSpeakerDiarizer` against the owner's real ~30:12
two-person imported recording (`mix.wav`), never modifying the recording folder. **Fixed(2)**
(matchThreshold 0.8, 6 workers): finished in 4m13.4s, log line "100 local -> 2 global speakers,
804, 815"; the harness's own post-merge span totals were cluster 0 = 91 spans / 799.4 s speech
(00:00:18.07-00:30:06.33) and cluster 1 = 134 spans / 811.2 s speech (00:00:20.21-00:30:10.36) —
both clusters clear the >=60 s pass bar. Re-running `SpeakerAssigner.Assign` against the saved
507-segment `transcript.json` (read-only) with a first-appearance mapper produced 2 distinct
speaker ids with a plausible split: `imported-1` 211 segments, `imported-2` 296 segments. This
confirms the fix: the same recording previously collapsed to a single speaker end-to-end. **Auto**
(threshold 0.8, expectedSpeakerCount 0): finished in 4m23.6s, log line "100 local -> 1 global
speakers, 1619"; the harness saw 1 cluster of 190 spans / 1603.2 s speech. This is a *lower* count
than the earlier pre-fix measurement of 4 speakers at the same threshold (see
`docs/transcription.md`) — that earlier count was raw cluster labels, not mass, and mass-aware
absorption now merges the small non-substantive clusters into the one large cluster that already
contained both real speakers merged together; threshold 0.8 still does not achieve the true 2-speaker
split in Auto mode, so the existing "prefer an explicit count" guidance is unchanged and, if
anything, more clearly correct. WPF smoke test: two launch/close cycles, `WhisperDesk` main window
title appeared within 20 s each time, `CloseMainWindow()` led to a clean exit (exit code 0) within
15 s each time, and the 18 new `whisperdesk-20260912.jsonl` log lines were all Information (0
Error/Fatal). The GUI-driven re-run (Transcribe with 2 speakers through the UI, Speaker view showing
two speakers) was **not performed** and is left to the owner.

**Second root cause found the same evening.** The owner then ran the actual GUI end-to-end
(Transcribe, speakers=2, the same 30:12 imported recording) instead of the read-only harness above.
The 22:27 log showed the diarizer and assigner both working correctly — "100 local -> 2 global
speakers, SpeakerSeconds [815, 804]" and "AssignedSpeakers 2 … SegmentCount 507, Requested 2" — but
the saved `transcript.json` still had `speakers: [imported-1]` with all 507 segments on
`imported-1`. Root cause: `WhisperNetTranscriptionEngine.TranscribeCoreAsync` builds the final
`Transcript` object with `Speakers` left at its empty default and immediately calls
`TranscriptSpeakers.EnsureConsistent`; `EnsureConsistent`'s first loop treated every segment id
absent from the (empty) `Speakers` list as dangling and reset it to the source default
(`imported-1`), erasing `imported-2` and every other diarized id before the method's own
missing-speaker-creation step ever saw them. `TranscriptRepository`'s load path never showed this
symptom because a saved v2 file already carries a populated `speakers` list. The fix narrows the
reset condition: a segment id is now reset only when it is null, or unknown to `Speakers` *and*
inconsistent with the segment's source (per a new `IsIdConsistentWithSource` helper — `you`/`You`,
`computer-*`/`Computer`, `imported-*`/`Imported`, `manual-*`/any source); an unknown-but-consistent
id is left alone and gets a `Speaker N` entry created, which is exactly the existing behavior a
freshly generated transcript needs. This bug existed since checkpoint 8: the earlier real-file
checks (above, and checkpoint 8b) measured `SherpaSpeakerDiarizer`/`SpeakerAssigner` directly or
against previously loaded transcripts, and never exercised the engine's finalize step with a fresh,
empty `Speakers` list, so diarization never actually reached a saved file with more than one
speaker on the diarized track. The GUI-driven end-to-end run (Transcribe with 2 speakers through the
UI, confirming the saved transcript and Speaker view both show two speakers) is still owed by the
owner and is **not** claimed as passed here.

### Post-checkpoint-9 fix: speaker rename hang (2026-09-14)

The owner's `whisperdesk-20260914.jsonl` log showed a transcription of a real 31:50 imported
recording (828 segments) finish at 09:06:19, then a fresh "Application started" line at 09:08:51
with no "shutting down" line and no Error/Fatal in between — the process was killed, not an
exception. The Windows Application event log recorded an `Application Hang` (event 1002) and a WER
`AppHangB1` report for `WhisperDesk.App.exe` at 09:08:45: "stopped interacting with Windows and was
closed," a UI-thread hang the owner had to force-close, not a crash (the WER report carries no
stack). The saved `transcript.json` (`edited=false`) showed only two speakers, matching the
already-diagnosed `EnsureConsistent` collapse bug fixed above, whose fix was sitting uncommitted and
unbuilt in the working tree at the time; the "Speaker 2" being renamed was almost certainly one the
owner created with **Add speaker**, but the rename hot path is identical either way.

Root cause: `MainWindow.xaml`'s speaker-name `TextBox` binds with `UpdateSourceTrigger=PropertyChanged`,
so every keystroke fired `TranscriptionViewModel.OnSpeakerNameChanged`, which called
`RebuildTurns()` — `Turns.Clear()` followed by re-`Add`ing every turn (278 for this transcript).
`Turns` feeds a non-virtualized `ItemsControl` (a `StackPanel` inside a `ScrollViewer`), so each
keystroke discarded and re-templated 278 `Border`/`Grid`/`Button`/`TextBlock` containers holding
~32 minutes of paragraph text and re-measured all of it synchronously on the UI thread, then
`ApplySearch()` re-scanned every segment and turn on top of that. Per keystroke that is hundreds of
milliseconds to seconds on a transcript this size; typing a name back-to-back stacked hangs until
Windows ghosted the window and the owner closed it. The rebuild was also pointless for a rename:
turn grouping never changes when only a name changes.

The fix: `SpeakerTurnViewModel`'s `SpeakerName` now resolves the current name live through a
`Func<string?, string>` (the same pattern `TranscriptSegmentViewModel` already used) instead of
reading the frozen `SpeakerTurn.SpeakerName` record field, and gained a `RefreshSpeakerName()`
method that raises `PropertyChanged` without touching the collection.
`TranscriptionViewModel.OnSpeakerNameChanged` no longer calls `RebuildTurns()` or `ApplySearch()`;
it reads the renamed speaker's id off the `SpeakerViewModel` sender and refreshes only the segments
and turns whose `SpeakerId` matches, in place. Segment reassignment (`OnSegmentSpeakerChanged`) is
unchanged — grouping genuinely changes there, and it fires once per action, not once per keystroke.

Validation (2026-09-14): Release x64 solution build was 0 warnings, 0 errors, both before this fix
(after committing the already-diagnosed `EnsureConsistent` fix above: 279 passed, 0 failed, 0
skipped) and after it (280 passed, 0 failed, 0 skipped — the one new
`RenamingSpeaker_RefreshesLabelsInPlace_WithoutRebuildingTurns` test, which asserts zero
`Turns.CollectionChanged` events and the same turn-object reference across two simulated keystrokes).
The GUI check called for in the plan — reopening the owner's real 31:50 recording, adding or
renaming a speaker by typing character by character, and confirming the window stays responsive —
was **not performed** by the assistant and is left to the owner; this pass changed only ViewModel
code with no DI/XAML change, so per `AGENTS.md` a WPF smoke test was not separately run either.

### Post-checkpoint-9 feature: transcript reading tab (2026-09-14)

The owner asked for the transcript to be easier to read and sift through in full screen: a completed
recording's transcript lived in a `MaxHeight="380"` scroll box near the bottom of a content column
capped at `MaxWidth="780"`, a small box surrounded by empty space on a maximized window.

- The completed-recording card is now two tabs sharing one header strip: **Recording** (playback,
  rename, tags, model/language/speaker controls — everything the card already had) and **Transcript**,
  a new full-height, full-width pane. `MainWindowViewModel.IsTranscriptTabSelected` (with derived
  `IsRecordingDetailsVisible`/`IsTranscriptPaneVisible`/`IsScrollingContentVisible`) drives which is
  shown; opening a recording that already has a transcript selects the Transcript tab automatically,
  finishing a fresh transcription jumps there via a new `TranscriptionViewModel.TranscriptionCompleted`
  event (raised only for a real, non-empty transcribe run — never a load or a save), starting a new
  recording or deleting the current one returns to the Recording tab, and `Ctrl+T` or the header's
  pill-style tab toggle switch between them at any time.
- The reading column is a virtualized `ListBox` (deliberately not wrapped in a second `ScrollViewer`,
  which would disable virtualization and reintroduce the non-virtualized-rebuild conditions behind the
  speaker-rename hang fixed above) so search matches, seeks, and speaker reassignment can scroll the
  affected paragraph or segment into view via a small code-behind `ScrollIntoView` handler (presentation
  logic only). A right-hand options panel holds the existing Speakers/Segments display toggle, a new
  show-timestamps checkbox, a font-size stepper ("A− 15 A+"), and the existing speaker list/rename rows.
- Each speaker gets a stable `SpeakerViewModel.ColorIndex` (assigned in list order when speakers are
  added, so the mic speaker `you` is always index 0) resolved to one of six frozen brushes by the new
  `SpeakerColorConverter`, so speaker labels are colour-coded consistently across the Speakers view,
  Segments view, and options panel.
- Two new persisted `ApplicationSettings` fields, round-tripped the same way `TranscriptViewMode`
  already was: `TranscriptFontSize` (12-24 double, default 15, clamped both when read from and written
  to settings) and `ShowTranscriptTimestamps` (bool, default true).
- One deliberate behavior change: clearing the transcript search box (as opposed to searching for a
  term with no matches) now also clears `SelectedTranscriptSegment`, instead of leaving whatever was
  the last search match selected indefinitely. This was necessary so the reading view's highlighted
  turn/segment does not stay highlighted with no search text to justify it.

Validation (2026-09-14, across the two implementation stages and this documentation stage): Release
x64 solution build was 0 warnings, 0 errors at every stage. Test count went 280 (before this feature)
to 290 (10 new: `OpeningRecordingWithTranscript_SelectsTranscriptTab`,
`OpeningRecordingWithoutTranscript_SelectsRecordingTab`,
`ShowRecordingTabCommand_ThenShowTranscriptTab_TogglesPanes`, `NewRecordingCommand_ClearsTranscriptTab`,
`ShowSettings_HidesTranscriptPane_AndRestoresItOnClose`, and `TranscriptSettings_RoundTripThroughStore`
in `MainWindowViewModelTests`; `FontSize_ClampsAndSteps`, `SelectedTurn_FollowsCurrentSearchMatch`,
`SpeakerColorIndex_IsStablePerSpeaker_AndFollowsReassignment`, and
`TranscriptionCompleted_RaisedOnlyForRealTranscription` in `TranscriptionViewModelTests`; the existing
settings round-trip test in `SettingsTests` was additionally extended, not counted as new, to assert
`TranscriptFontSize`/`ShowTranscriptTimestamps` round-trip and default correctly). A controlled WPF
startup/shutdown smoke test on the built Release exe (XAML and DI-adjacent changes) found a live
`WhisperDesk` main window by polling `MainWindowTitle`, `CloseMainWindow()` exited the process within
15 s, and `whisperdesk-20260914.jsonl` gained 13 new lines, all Information level (0 Error/Fatal); it
went from 57 to 70 lines.

The GUI walk-through of the new pane — opening a real transcribed recording, maximizing the window,
toggling Speakers/Segments and show-timestamps, stepping the font size and confirming it survives a
restart, renaming a speaker character-by-character and watching for a freeze, searching and confirming
Prev/Next scroll a match into view, clicking a timestamp to confirm seek, editing and saving a segment,
and pressing `Ctrl+T` — was **not performed** by the assistant. A desktop-automation attempt to
screenshot the running dev build failed because the tool cannot attach to an unpackaged (non-installed)
executable; no other UI-automation tool was available. This is left to the owner as manual-test-plan
row **T9 — Transcript tab reading view [BLOCKING]**, added to `docs/manual-test-plan.md` and to
`docs/acceptance/0.4.0-beta.1.md`/`TEMPLATE.md` as `NOT RUN`.

### Checkpoint 10 — silence-gated transcription and hallucination cleanup (0.5.0-beta.1)

Status: Implementation complete; consolidated manual gate NOT RUN (2026-09-15)

The owner's 2026-09-14 recording (32 minutes, Large v3 Turbo, 828 segments) showed Whisper
hallucinating on non-speech audio in three ways, all present in its `transcript.json`: roughly one
`Thank you.` per 30-second silent window on each track (44x on the microphone track, plus dozens more
on the computer track), a 148-segment run of `I'm happy to answer any questions.` and a 99-segment
run of `I think it's a little bit more.` (each window's decoding was conditioned on the previous
window's text, so one bad window poisoned the next), and 49 sub-100ms stub duplicates immediately
after real segments (timestamp-token artefacts). None of this is a new bug in this codebase; it is
whisper.cpp's own built-in no-speech skip (`no_speech_prob > 0.6 && avg_logprob < -1.0`) failing to
fire because Whisper decodes phrases like "Thank you." with high confidence.

- Added an optional, explicitly downloaded Silero VAD model
  (`src/WhisperDesk.Transcription/Speech/SileroVadModelManager.cs`, implementing the new
  `ISpeechModelManager`) at `%LOCALAPPDATA%\WhisperDesk\Models\vad\ggml-silero-v5.1.2.bin` (885,098
  bytes, Hugging Face `ggml-org/whisper-vad` pinned to commit
  `9ffd54a1e1ee413ddf265af9913beaf518d1639b`, SHA-256 verified 2026-09-15), mirroring
  `SpeakerModelManager`'s explicit/cancellable/`.part`-staged/atomic-rename pattern. The behavior is
  always on when the model is installed, with no setting to disable it; when it is not installed,
  transcription runs ungated exactly as before and the completion status line ends with "silence
  skipping unavailable: silence detection model is not installed."
- Added `ISpeechDetector`/`SileroSpeechDetector.cs`, which runs the bundled Whisper.net 1.9.1 Silero
  VAD (`WhisperVadFactory`) CPU-only (threshold 0.5, minimum speech 250 ms, minimum silence 300 ms,
  200 ms padding) over each track's preprocessed 16 kHz mono audio, and the pure, unit-tested
  `SpeechRegions.Build` (`SpeechRegions.cs`), which pads (0.4 s), merges (gap < 1.0 s), drops
  short regions (< 0.5 s), and splits long regions (> 60 s, at the largest internal VAD gap) to turn
  raw VAD spans into the regions actually fed to Whisper. `Mono16kSamples.cs` extracts the
  whole-track float-array loader shared by `SileroSpeechDetector` and `SherpaSpeakerDiarizer` (the
  latter's own copy was removed in favor of the shared helper).
- `WhisperNetTranscriptionEngine`'s per-track loop now detects speech first (when the model is
  installed), builds `.WithNoContext()` unconditionally into the Whisper builder (stopping one
  window's hallucinated text from conditioning the next — the direct fix for the 148/99-segment
  repetition loops), and processes each speech region as its own `ProcessAsync` call on the same
  processor with segment timestamps offset back to the track's absolute time. A VAD detection
  failure (e.g. a corrupt model file) is a track warning, not a track failure: it is logged, added to
  the transcript's `errors`, and the track falls back to the original whole-track ungated path,
  exactly like a diarization failure. A track with zero speech regions legitimately produces zero
  segments and is still reported `Complete`.
- Added the pure, unit-tested `TranscriptCleaner.Clean` (`TranscriptCleaner.cs`), applied to every
  track's segments (gated or not) before `SpeakerAssigner.Assign` so a hallucination can never
  receive a speaker id or shift `computer-N`/`imported-N` numbering. Four rules run in order: drop
  sub-100ms stubs; drop an exact-duplicate segment within 250 ms of the prior kept segment; collapse
  a run of 3+ consecutive identical-text segments to its first member; and drop a segment whose
  normalized text is in a small fixed silence-phrase set (`thank you`, `thanks`, `you`, `thanks for
  watching`, `subtitles by the amara.org community`, `bye`, empty) but **only** where VAD spans are
  available for the track and none overlap the segment — the load-bearing invariant that a real
  "Thank you." spoken during a VAD-confirmed speech region, or on a track with no VAD data at all, is
  never removed on text alone. Both the speech-detection line
  (`Speech detection for {Source} in recording {RecordingId}: {RegionCount} region(s),
  {SpeechSeconds}/{TrackSeconds} speech second(s)`) and the cleanup line (`Transcript cleanup for
  {Source} in recording {RecordingId}: {Stubs} stub(s), {Duplicates} duplicate(s), {Repeats}
  repeat(s), {SilencePhrases} silence phrase(s) dropped ({TotalDropped} total)`) log numeric counts
  only, never transcript text.
- Added `TranscriptionViewModel` members mirroring the existing speaker-model UI shape
  (`IsSpeechModelInstalled`, `SpeechModelStateLabel`, `CanDownloadSpeechModel`,
  `CanRemoveSpeechModel`, `DownloadSpeechModelCommand`, `RemoveSpeechModelCommand`, sharing the
  existing download-cancellation token) and appended the "silence skipping unavailable" suffix to the
  completion status when the model is missing. `MainWindow.xaml` gained a state label plus
  **Download silence detection model** / **Remove silence detection model** buttons under the
  speaker-model buttons on the completed-recording transcription card, with
  `AutomationProperties.Name` set and no code-behind logic. `App.xaml.cs` registered
  `ISpeechModelManager`/`ISpeechDetector` next to the existing `ISpeakerModelManager`.
- Bumped the canonical version in `Directory.Build.props` to `0.5.0-beta.1` (the sole version
  source); updated `docs/transcription.md` (new "Silence detection and cleanup" section and revised
  pipeline-overview steps: preprocess → speech detection → Whisper per region → cleanup → speaker
  identification → merge), `docs/manual-test-plan.md` (new blocking rows **M4 — Silence-detection
  model download, hash verification, and removal** and **T10 — Silence gating and repetition
  cleanup**), `docs/acceptance/0.5.0-beta.1.md` (new consolidated record, superseding
  `0.4.0-beta.1.md`, carrying every prior row forward as `NOT RUN` plus M4/T10), `docs/acceptance/README.md`,
  `CHANGELOG.md`, `AGENTS.md`, `CLAUDE.md`, and `README.md`'s feature list.

Validation (2026-09-15): Release x64 solution build was 0 warnings, 0 errors. Full test suite: 320
passed, 0 failed, 0 skipped (30 new: 6 in `SileroVadModelManagerTests` — hash-mismatch cleanup,
cancel-leaves-no-`.part`, delete removes stray `.part`, `IsInstalled`/`ApproximateSizeBytes`/
`ModelPath` — using the same fake-`HttpMessageHandler` approach as `SpeakerModelManagerTests`; 8 in
`SpeechRegionsTests` — empty input, padding clamps at 0/duration, gap merge threshold, minimum-region
drop, maximum-region split at the largest internal gap and its hard-cut fallback, unsorted input,
invalid spans ignored; 12 in `TranscriptCleanerTests` — each rule in isolation, rule ordering (stub
removal changes what the duplicate check compares against), a genuine "Thank you." inside VAD-detected
speech surviving, a "Thank you." outside speech being dropped, the blocklist being skipped entirely
with no VAD spans, report counts, order preservation, and non-mutation of surviving segments; 4 in
`TranscriptionViewModelTests` — download/remove command enablement during `IsBusy`, and the
completion-status suffix appearing only when the stub speech model manager reports not installed).
`git diff --check` reported no whitespace errors.

Not yet done and explicitly not claimed as passed: the real-model check the plan calls for (download
the silence-detection model in-app, re-transcribe the owner's real 2026-09-14 recording, and compare
segment/repeat counts against the existing `transcript.json`) has **not** been run in this pass — it
requires the actual model download and native Whisper inference, which this documentation/version
pass did not perform. No controlled WPF startup/shutdown smoke test was run for this pass either,
even though `App.xaml.cs`/`MainWindow.xaml` changed, because that check belongs to whichever pass
last touches the DI/XAML code; it is still owed before this checkpoint can be considered
smoke-tested. Manual-test-plan rows **M4** and **T10** (and every previously NOT RUN row, including
M3/T5/T6/T7/T8/T9/L1-L3) remain `NOT RUN` in `docs/acceptance/0.5.0-beta.1.md` and need a human
operator using the real UI and real hardware.

### Post-checkpoint-10 fix: multi-channel capture devices (2026-11-17)

Status: Fixed in code and covered by unit tests; NOT verified against a real four-channel device.

The owner's work laptop failed the moment **Record** was pressed, with `No channel conversion from 4
to 2 channels`. That message comes from NAudio.Extras itself (confirmed by inspecting the shipped
`NAudio.Extras.dll` strings and reproduced in a unit test): `CaptureMixerInput` adapts only a
matching channel count or mono-to-stereo, so handing it the raw capture format of anything wider
threw a `NotSupportedException` inside `RealtimeSourceWriter`'s constructor. A four-channel WASAPI
mix format is normal for a laptop microphone array, and a surround render endpoint captured through
loopback would have failed the same way. Because `NotSupportedException` was not in the per-source
`catch` filters of `TryCreateMicrophone`/`TryCreateComputerAudioAsync`, the whole start aborted
instead of degrading to the one source that could still open.

- Added `src/WhisperDesk.Audio/Capture/CaptureChannelDownmixer.cs`: a per-source fold-down of any
  capture format wider than stereo into 32-bit IEEE float stereo at the source's own sample rate,
  leaving the mixer with nothing but its usual resampling. It decodes 32-bit IEEE float and
  16/24/32-bit integer PCM containers, carries a packet that ends mid-frame over to the next packet
  rather than skewing every later channel, and clamps the result to +/-1.
- Fold-down weights: when the format is a `WaveFormatExtensible` whose channel mask is non-zero and
  whose set-bit count matches the channel count (and which has a front pair), each speaker position
  folds onto the front pair at conventional coefficients (front 1.0, centre and surrounds -3 dB, LFE
  dropped so it cannot become rumble on both sides) and the weights are deliberately **not**
  normalised — stereo content through a surround endpoint leaves the back channels silent, and
  normalising would make that recording several dB quieter than the same material on a stereo
  endpoint. Without a usable mask the channels are unlabelled (a microphone array's raw capsules,
  typically all carrying the same voice), so they are averaged, which holds unity gain where summing
  four correlated capsules would clip.
- `RealtimeSourceWriter` now adds its mixer input in the folded-down format and exposes
  `MixerInputFormat`; `RecordingService` logs the fold-down once per source and now also treats
  `NotSupportedException` as a per-source failure, so one unusable device leaves the other source
  recording and writes the reason into `recording.json`.
- 19 new tests in `tests/WhisperDesk.Tests/CaptureChannelDownmixerTests.cs` cover the quad and 5.1
  layouts, the unmasked averaging fallback, a mask that disagrees with the channel count, 16- and
  24-bit PCM scaling and sign extension, mid-frame packet splits, sub-frame packets, clamping,
  non-finite samples, the unsupported-container error, and - as a regression record - that
  `CaptureMixerInput` rejects a four-channel source while accepting this fold-down of it.

Not verified: no four-channel or surround capture device was available here, so the fix has not been
exercised against real hardware. The owner's work laptop pressing **Record** successfully is the
real check, recorded as manual-test-plan row **S6**.

Released as `0.5.1-beta.1` (tag `v0.5.1-beta.1`) on 2026-11-17 at the owner's explicit request, with
the consolidated gate still waived and unrun.

### Post-checkpoint-10 feature: transcript editing in the reading view and find/replace (2026-11-25)

Status: Implemented, built, and unit-tested; the GUI walk-through is NOT RUN (manual-test-plan row
**T11**).

The owner asked to correct spelling and redact sensitive text from the transcript as it is read, with
the change persisting to the stored transcript. Per-segment editing with **Save edits** already
existed, but only in the Segments view; the Speakers (reading) view was read-only `TextBlock`s, and
there was no way to fix or redact a recurring name in one action.

- Added `src/WhisperDesk.Transcription/TranscriptTextEditing.cs`, a pure helper with two jobs.
  `ApplyTurnEdit` writes an edited speaker-turn paragraph back over the segments that produced it:
  it rebuilds the paragraph exactly as `TranscriptSpeakers.GroupIntoTurns` does, locates the edit as
  the single changed span between the common prefix and common suffix of the old and new paragraph,
  and maps that span onto the segments it covers — the first covered segment takes the replacement
  text and any further covered segment is emptied. A correction or redaction inside one segment
  therefore touches only that segment; only an edit straddling a segment boundary merges text into
  the earlier one. `Replace`/`ReplaceFirst` do case-insensitive (`OrdinalIgnoreCase`) replacement
  and resume after the replacement, so replacing `Jon` with `Jonathan` cannot match itself.
- `SpeakerTurnViewModel.Text` is now settable and raises `TextEdited`; the reading view binds it with
  `UpdateSourceTrigger=LostFocus`, so a paragraph is committed once rather than per keystroke.
  `TranscriptionViewModel` handles the event, applies the write-back, refreshes the segment rows from
  the model, and rebuilds the turn grouping.
- `TranscriptionViewModel` gained `ReplaceText`, `CanReplace`, `ReplaceCurrentMatchCommand`, and
  `ReplaceAllMatchesCommand`. Replace-current resumes the match cursor where it was instead of
  jumping back to the top. Both commands only change `Text`, so **Save edits** and the `edited` flag
  work exactly as they already did, and `originalText` keeps Whisper's wording for auditability (the
  owner's explicit choice: redaction is text-only, and the source WAVs are never touched).
- Transcript-view search highlighting moved from `CurrentCultureIgnoreCase` to `OrdinalIgnoreCase`,
  matching both the library-wide `TranscriptSearch` index and the replace helpers, so highlighting,
  Prev/Next, and replace cannot disagree.
- `TranscriptExporter` now skips a blank-text segment in SRT and VTT (renumbering SRT cues), so a
  redacted segment no longer exports as a speaker-labelled empty cue.
- `MainWindow.xaml`: the Speakers view's paragraph `TextBlock` became a transparent borderless
  `TextBox` (the same treatment the Segments view already used), and the Transcript toolbar gained a
  replacement box plus **Replace** and **Replace all**, both disabled until the search has a match.
- 24 new tests (16 in `tests/WhisperDesk.Tests/TranscriptTextEditingTests.cs`, 7 in
  `TranscriptionViewModelTests.cs`, 1 in `TranscriptExporterTests.cs`) cover in-segment corrections
  and redactions, boundary-spanning edits, clearing a paragraph, appending, blank-segment skipping,
  the no-op case, `OriginalText`/timing preservation, case-insensitive and self-overlapping replace,
  empty-replacement redaction, save round-trip, and the subtitle blank-cue skip.

Not verified: no visual GUI walk-through of the editable paragraph or the new toolbar buttons was
performed (the smoke test only launches and closes the window), and nothing was edited against a
real recording. That is manual-test-plan row **T11**.

### UI redesign — stages 1 and 2, the theme layer (2026-12-01)

The owner asked for a lighter, rounder visual direction (Plaud-like surfaces, Obsidian-like
recessed sidebar and raised content sheet) with no loss of functionality, and decided two things:
the accent is **violet**, and **both light and dark themes ship** behind one set of brush keys.
Mocks for all seven screens are in a design canvas linked from `docs/redesign-theme-plan.md`,
which holds the six-stage plan and is the authoritative description of the remaining work.

Stages 1 and 2 landed together at `9a7ff82` because the application is visually incoherent between
them:

- `src/WhisperDesk.App/Themes/Light.xaml` and `Dark.xaml` define the same 35 keys, named for the
  role a colour plays rather than its hue. `ThemeDictionaryTests` fails the build if the two key
  sets diverge, because a key present in only one theme throws at runtime on whichever screen uses
  it.
- `App.xaml` is now only merged dictionaries. **Index 0 is the active theme and is the slot the
  stage 5 switch replaces; nothing may be inserted before it.**
- `Themes/Controls.xaml` holds every style `App.xaml` used to carry. All brush references are
  `DynamicResource`: a `StaticResource` resolves once at load and would not follow a theme swap, so
  this is what makes switching possible at all, and a test enforces it. Radii moved to the 10/14
  scale, and hover became an explicit `ControlHoverBrush` instead of `Opacity="0.86"`, which reads
  as a wash-out on a light ground. `TextBox` and `ProgressBar` gained templates so they can round
  their corners; `Slider`, `PrimaryButton`, `DangerButton` and `IconButton` were added for stage 3.
- `MainWindow.xaml` kept its layout; only its colours changed. Its nine literal hex values became
  keys, including the two transcript row states, which mean "search match" and "selected" rather
  than two shades of one thing.
- `SpeakerColorConverter` held a sixth palette hardcoded in C#: six pale colours drawn as
  *foreground* text, unreadable on a light ground. They moved into both themes as
  `SpeakerBrush0`–`5`, with the old palette kept as a frozen fallback for when no `Application`
  exists. A converter returns a brush once per evaluation, so **these do not follow a live theme
  switch until stage 5 re-raises the speaker colour notifications**.

Verified: Release x64 build with 0 warnings, 371 tests passing, and a WPF startup/shutdown smoke
test (window stayed up 8 s, closed with exit code 0, no Warning/Error/Fatal log entries).

Not verified: **nobody has reviewed the new palette on screen.** There is no automated UI coverage,
so the smoke test proves only that every resource key resolves.

### UI redesign — stages 3, 5 and 4 (2026-12-01)

Stages 3 (shell and layout: `984477e`, `8dd71d9`, `330a64b`, `d089b42`) and 5 (the theme switch:
`5679e4d`, with `cddcab8` making **Light** the default rather than following Windows) landed before
stage 4. `ApplicationSettings.Theme` is the one new settings key, `Services/ThemeService.cs` swaps
the merged dictionary at index 0, and settings now opens as a nine-section list rather than one
long scroll.

Stage 4 (`e9acd4d`) restyled the transcript tab: the display controls moved up into the toolbar,
find/replace onto a strip of its own beneath it, the reading column onto a 740 px measure with the
timestamp in a collapsing left gutter and no row dividers, the right-hand panel into speaker cards
with inline rename, and the transport into pills. `Themes/Controls.xaml` gained
`TranscriptParagraph`, `TransportButton` and `TransportPrimaryButton`. The five things the mock
shows that were deliberately left out — exact 1.72 line-height, a forced 15.5 px size, a
per-speaker split button, the "Re-run" block and the playback-speed and "view original" controls —
are listed with their reasons in `docs/redesign-theme-plan.md`; three of them have no view-model
behind them and the other two would change editing behaviour or override a persisted user setting.

#### Two alignment defects the owner found on first sight (2026-12-01)

The first on-screen review of the redesign caught two faults of the same kind, both invisible to
every automated check because WPF resolves layout at render time:

- **Transcript rows did not share a left edge.** The reading measure was on each row
  (`MaxWidth="740" HorizontalAlignment="Center"` on the row `Border`). A centred element with no
  width of its own shrinks to its content, so each row sized itself to its own text and centred
  independently, carrying the timestamp gutter with it. The measure now sits on the `ListBox`
  (`MaxWidth` 740 for Speakers, 820 for Segments, centred) and the rows stretch to fill it. A
  consequence worth knowing: the scrollbar now sits at the right edge of the reading column rather
  than the pane edge.
- **Library rows collapsed to their own text.** The implicit `Button` template hard-coded
  `<ContentPresenter HorizontalAlignment="Center" …/>`, discarding the `HorizontalContentAlignment`
  the control asks for. Each library row is a `Button` that asks for `Stretch`, so rows floated and
  the duration ran into the time, the `*` column having no width to give. The template now
  template-binds both alignments, with style setters defaulting them to `Center` so every other
  button keeps its look. That row is the only place in `MainWindow.xaml` that asks for `Stretch`.

This second one dates from stage 1+2, not stage 4: it had been wrong in the library since the
control templates landed, and no build, test or smoke test could see it.

`ControlTemplateTests` now guards it — `ImplicitButtonTemplateHonoursContentAlignment` and
`ImplicitButtonStyleStillCentresContentByDefault`. The first was confirmed to fail against the old
hard-coded template before the fix was restored, so it is a real guard and not a tautology. It
cannot catch the general class of defect, only this instance of it; the general class needs eyes.

`ThemeDictionaryTests` gained `EveryReferencedStyleKeyExists`, which fails the build on a
misspelled `{StaticResource …}` style key. That matters here because a bad key inside a
`DataTemplate` throws the first time a transcript is opened, not at startup — which is exactly what
the startup smoke test cannot see.

### UI redesign — mock fidelity, stages A-E (2026-12-08)

The owner compared the restyle with the mocks and found it had changed the palette and radii but
kept the old layout, and asked for a 100 % match including the controls and features the mocks
draw. Decisions: build the drawn features for real, bundle Inter, keep the library sidebar on the
Transcript and Settings screens, and implement with Sonnet subagents reviewed by Opus. Plan, commit
list, corrections and deliberate deviations: `docs/redesign-mock-fidelity-plan.md`.

- **A `dc79b19`** — Inter 4.1 (four static TTFs + `Inter-OFL.txt`, now permitted committed
  binaries; the notice ships under `Licenses\`), the full token set in both themes, the control
  style set, `TrackedText` (letter-spaced labels), `HighlightedText`, and a custom `WindowChrome`
  title bar with the Windows 11 snap-layout hit test (`Controls/WindowCaption.cs`).
- **B `87bcc6d`** — sidebar, recorder and recording screens; `InputLevelMonitor`
  (`WhisperDesk.Audio/Monitoring`) meters the selected sources before recording, writes nothing,
  and is stopped and awaited before `RecordingService.StartAsync` (tested with fakes and with the
  real monitor over fake captures); extensible-format metering fix; pill-radius fix.
- **C `1f3e670`** — completed-recording screen; `WaveformService` (streaming, cancellable,
  memory-only cache); ±15 s skip; optional `TranscriptionElapsedMs` and `ComputeBackend` on
  `transcript.json` (schema stays 2).
- **D `7da51ae`, `d2bfc69`** — transcript screen with click-to-edit paragraphs (same `LostFocus`
  `Text` binding), inline highlights, 1.72 line height, "Edited · view original", per-speaker split;
  in-house WSOLA `TimeStretchSampleProvider` behind `IPlaybackService.PlaybackRate` (no new
  package); `SpeakerReidentifier` re-runs only diarization on an existing transcript, sharing
  `SpeakerTrackAssignment`/`SpeakerClusterIds` with the engine (engine behaviour unchanged).
- **E `2e533b8`** — Settings to mock 5 with a per-row Models table (progress + Cancel), toggle
  switches and segmented pickers; dark pass needed no key changes.

Verified: every commit built Release x64 with zero warnings, passed all tests (852 after E),
`git diff --check`, and the startup/shutdown smoke test; each screen was compared as a headless
render with its mock. The idle monitor ran once against the real speaker loopback (which found the
extensible-format bug). Not verified: anything on the real window — title-bar behaviour and snap
layouts, real microphone metering and the Windows mic-in-use indicator, the waveform on a long
recording, audible quality at each speed, real re-identification (speaker models not installed
here), real model and CUDA-pack downloads from the new rows, and both themes by eye. Those are rows
R6-R12 in `docs/manual-test-plan.md`, all NOT RUN.

Verified for stage 4: Release x64 build 0 warnings / 0 errors, 387 tests passing, and a controlled
WPF startup/shutdown smoke test on the rebuilt Release exe (live window titled `WhisperDesk` after
9 s, `CloseMainWindow()` exit code 0, no `Error`/`Fatal`/`XamlParseException` entries in
`whisperdesk-20261201.jsonl`).

Not verified for stage 4: **the transcript pane has not been looked at with a real transcript in
it.** The smoke test realises the toolbar, the options panel and the playback bar, but WPF does not
instantiate a `DataTemplate` until there are items, so the turn and segment rows — the rows, the
gutter, the hover/match/selection colours and the in-place paragraph editor — are proved only by
the resource-key tests, not by having been seen.

### Work-laptop log review fixes: transcription (2026-12-04)

A review of the work laptop's logs (11 Nov - 4 Dec) produced a remedy plan; these three small
transcription fixes landed together (Fix 2, 5 and 6 of that plan).

- **One speaker skips diarization.** Six `Fixed(1)` runs had spent about 19 minutes in sherpa-onnx
  only to put everything on one speaker. When `ExpectedSpeakerCount == 1` the engine now skips
  `ISpeakerDiarizer` and assigns every segment of the diarized track to cluster 0 through the same id
  mapper (`SingleSpeakerAssignment`), so the ids match what a real one-speaker diarization yields. It
  logs `Speaker identification skipped for {Source}: 1 speaker requested` and keeps the
  `Speaker assignment ...` line. `TranscriptionViewModel` no longer treats missing speaker models as
  "skip speaker identification" for a one-speaker request, because that path needs no models.
- **Every cancellation is logged once.** `TranscribeCoreAsync` now wraps the whole body, so a cancel
  before the first track or during the model load (previously unlogged) is logged like any other.
- **The real GPU name is logged.** `WhisperNativeLogBridge.TryParseDeviceName` takes the name from
  the `ggml_vulkan: 0 = <name> | ...` or `ggml_cuda...: Device 0: <name>, ...` line instead of the
  last line containing "device" (which was `Found 1 Vulkan devices:`).

Tests: `SingleSpeakerAssignmentTests` (3 tests/cases incl. equality with the diarizer path and no
diarizer call), one `TranscriptionViewModelTests` case (one speaker, models missing), and bridge
parsing tests built from the literal log lines. The engine's native Whisper loop itself is not unit
testable, so the skip branch and the single cancel log line are covered by construction and the
helpers only; no real transcription was run for this change (NOT RUN).

### Work-laptop log review fixes: playback survives an output-device change (2026-12-04)

Fix 3 of the log-review plan. On 4 Dec 11:28 and 11:29 the logs show `Playback stopped
unexpectedly` (`AudioDeviceDisconnectedException`) after the output device changed, and playback
stayed dead until the recording was reopened (the user ended up restarting the app).

- `PlaybackService` now plays through an injectable `IPlaybackPlayer` (production:
  `WasapiPlaybackPlayer`, a thin wrapper over `WasapiPlayer`; the service's DI registration is
  unchanged because the factory is an optional constructor parameter). When the player stops with a
  device-invalidated error (`AudioDeviceDisconnectedException` or HRESULT `0x88890004`) the service
  rebuilds a player on the current default output device over the same open reader, so the position
  is kept, leaves it paused, logs Warning `Playback device changed; playback paused at {Position}`,
  and raises `PlaybackChanged` so the UI shows Play. The rebuild and the disposal of the dead player
  run on a thread-pool task that observes its own exceptions, never on the audio callback. If no
  output device can be opened, the service stays in a rebuild-needed state and the next `Play()`
  retries, rather than staying dead.
- `PlaybackServiceTests` (4 tests, fake player factory, no audio hardware): rebuild on device
  invalidation with position kept and paused, retry on `Play()` when no device was available, other
  errors do not rebuild, and a late event after `CloseAsync` creates no replacement.

NOT RUN: the real check (start playback, change the default output device or unplug the headset, and
confirm playback pauses and resumes on the new device with the position kept) needs hardware and is
the owner's. Nothing here has been tried against a real device change.

### Work-laptop log review fixes: nearly-empty requested speaker (2026-12-04)

Fix 4 of the log-review plan. A `Fixed(2)` run on 24 Nov returned `[1817, 19]` seconds and an `Auto`
run on 20 Nov returned `[1065, 15]`, with no warning, because the "substantive speaker" test used
the clusterer's 15 s absolute cap, which a 19 s speaker clears in a 30 minute recording.

- New `SpeakerSubstance` (`WhisperDesk.Transcription.Speakers`) is the one rule for the
  *warning*: a speaker is substantive only if it holds at least 5 % of the track's speech as well as
  the existing clamped 1-15 s floor. `SherpaSpeakerDiarizer`'s "requested N but only M substantive
  speaker(s)" warning and `TranscriptionViewModel`'s "Only N of M expected speakers could be told
  apart" status (which now sums segment seconds per speaker instead of counting distinct ids) both
  use it, so they cannot disagree. The clustering itself and Auto mode are not retuned; the
  constants moved from the diarizer into `SpeakerSubstance` with the same values.
- Tests: `SpeakerSubstanceTests` (the two logged cases, short-track and boundary cases, the clamp)
  and `TranscriptionViewModelTests` cases for a 1817 s / 19 s split (hint shown), two real speakers
  (no hint), and the existing one-speaker case, now sharing one helper.

Not verified: the diarizer log warning runs only inside the native sherpa-onnx path, so it is covered
through the shared rule, not by running a real diarization (NOT RUN).

### Work-laptop log review fixes: switch capture devices mid-recording (2026-12-04)

Fix 1 of the log-review plan, landed as four commits (1a-1d). Before it, an unplugged headset left the
track recording nothing until the recording was stopped by hand.

- 1a (engine): `ICaptureRecorder` / `ICaptureEndpointFactory` / `IAudioEndpointProbe` put the NAudio
  `WasapiRecorder` builder chains behind small interfaces (chains unchanged). `CaptureSource.SwitchToAsync`
  opens the new endpoint first, stops the old recorder (an expected stop, never reported as unexpected)
  and calls `RealtimeSourceWriter.Rebind`, so the same `mic.wav` / `computer.wav`, mixer and stopwatch
  timeline continue and the gap is silence. `recording.json` gained an optional `deviceChanges` array.
- 1b (UI): per-source device row with a **Switch...** picker under each meter, an "also switch computer
  audio" tick when the chosen microphone shares a Windows container id with an output device
  (`AudioDevicePairing`), `LiveSourceViewModel`, `RecordingAlerts`, and a banner. Existing theme keys only.
- 1c (recovery): a drop is a Warning, a `disconnect` entry, a taskbar flash (`IWindowAlertService`) and an
  open picker. `DeviceReconnectPolicy` probes the dropped endpoint every 2 s and reconnects unless the user
  picked something else.
- 1d (auto-stop): `NoSourceWatchdog` stops the recording after 5 minutes with no live source, through the
  normal stop path, with the issue `Stopped automatically: no audio source for 5 minutes.`; the banner
  counts down.
- Deviations from the plan: the new endpoint is opened before the old one is stopped (a failed open leaves
  the old device recording); "original endpoint" means the endpoint that dropped; disconnects are also
  recorded as `deviceChanges` with reason `disconnect`; the built-in container id placeholder is treated as
  none; a public `RecordingSourceKind` replaced the internal enum.
- Tests are hardware-free (fake recorders, endpoint factory, probe and clock): 425 after 1a, 434 after 1b,
  449 after 1c, 459 after 1d.

NOT RUN: manual rows S7-S10 in `docs/manual-test-plan.md` (switch with both devices attached, unplug and
pick, unplug and replug, five dead minutes). Nothing was tried against real hardware, so Windows container
id pairing on a real headset, the invalidated-device behaviour and the replug re-enumeration timing are
unverified.

### Code-review follow-ups to mid-recording device switching (2026-12-04)

Three findings from reviewing `b1badf1`, one commit each.

- Finding 1, mixer input leak: `RealtimeSourceWriter.Rebind` used to add a mixer input per switch or
  reconnect and never remove the old one, so every past endpoint stayed resampled and mixed for the rest of
  the recording, and NAudio's `MixingSampleProvider` throws `InvalidOperationException("Too many mixer
  inputs")` at 1024. Now a rebind to the same capture format (the usual reconnect of one device) reuses the
  existing input and meter; a different format retires the old binding. The pump removes a retired input
  from `RealtimeCaptureMixer.Output` (a `MixingSampleProvider`) at the start of `DrainUpTo`, once
  `BufferedFrames == 0` (or after 2 s regardless), so its queued tail is still written and only the
  resampler's few-sample tail can be lost. The object removed is the `PeakTrackingSampleProvider` tap that
  `AddInput` returned to the mixer, not `CaptureMixerInput.SampleProvider`; a test pins that against NAudio
  3.1.0. `RealtimeCaptureMixer` keeps its own private input list for first-sample anchoring; a stale
  entry cannot block or skew output because the anchor input anchored the timeline at `Start`. That list
  entry (and, for a retired format, its buffer) is not freed until the writer is disposed.
  Tests: 1,500 sequential rebinds keep the input count at 2 and the timeline monotonic; queued tail audio
  survives retirement; same-format reuse. 463 tests after this fix.
- Finding 2, no reconnect back-off: a source that dropped within 10 s of a successful automatic
  reconnect (a flapping Bluetooth headset) used to be probed every 2 s forever, with an issue line, a
  `deviceChanges` entry and a taskbar flash per cycle. `DeviceReconnectPolicy` now doubles the probe
  interval on each such rapid re-drop (2, 4, 8, 16 s, capped at 30 s) and returns to 2 s once a
  reconnected device has stayed up 60 s or the user picks a device. A drop 10-60 s after a reconnect
  leaves the interval alone. The windows are injectable (`CaptureSession` constructor) for tests.
  Noise: rapid re-drops 1-3 still get their normal issue line; the 4th adds one summary
  ("<Source> keeps disconnecting; retrying every 30 s") and later drops and reconnects add no session
  issue line (the log still records each). `deviceChanges` is not coalesced: every disconnect and
  reconnect is kept, bounded by the back-off. `SourceDeviceStatus.RapidRedrop` tells
  `LiveSourceViewModel` the source is mid-run, so the taskbar flash fires on the first drop only and an
  already-open picker is not re-listed (which would reset the user's selection). The flag is set when
  the policy is armed, a few instructions after `Disconnected`, so a UI poll landing in that gap could
  still flash once; this was judged harmless. Tests: 468 after this fix.
- Finding 3, re-picking the current device: the picker preselects the working device and Apply on it
  tore down and reopened a healthy endpoint (a short silent gap). `LiveSourceViewModel.CanApplySwitch` is
  now false while the selection is the current device and the source is not disconnected; a disconnected
  source may pick its own device (a manual "retry now"). The one exception is a microphone whose paired
  output is offered and ticked: Apply then moves only the computer track and skips the microphone switch.
  Engine guard: `CaptureSession.SwitchSourceAsync` and (re-checked under the gate)
  `CaptureSource.SwitchToAsync` return the new `SwitchOutcome.AlreadyActive` (counts as `Succeeded`) for a
  running, connected source on that id, without opening, stopping or recording anything.
  Tests: 474 after this fix.
- Optional, done: the "Recording stops in" countdown could flash during a switch on a single-source
  recording because `Started` is briefly 0. `CaptureSource.IsLive` (`Started` or a switch in flight) now
  feeds the no-source watchdog; a failed switch is not live afterwards. Tests: 475 after this.

### Transcript follows playback, and a scroll-jump investigation (2026-12-05)

The owner asked for three things in the Transcript tab: stop it "glitching back to the top" when
scrolling during playback, highlight the part being played and scroll along with it, and be able to
play while a transcription runs.

- **Playing-row highlight.** `TranscriptionViewModel.UpdatePlaybackPosition(position, isPlaying)` is
  called from `MainWindowViewModel.RefreshPlaybackValues()` on every UI tick. It binary-searches a
  start-ordered copy of the segments for the last one that has started (a gap keeps the previous
  segment), and marks exactly one `TranscriptSegmentViewModel` and one `SpeakerTurnViewModel`
  `IsPlaying`. Properties and `PlayingRowChanged` are touched only when the playing row changes,
  never per tick. The Speakers view highlights the whole paragraph, the Segments view the segment; no
  word-level highlight. Before audio has played, merely opening a recording highlights nothing; after
  a Stop (which resets the service position to zero) the highlight stays where it was
  (`NotifyPlaybackStopped`); scrubbing while paused moves it. `RebuildTurns()` and a transcript
  replacement re-resolve the playing row against the new instances, as `SelectedTurn` is. The row
  colours are the new `PlaybackRowBrush`/`PlaybackRowBorderBrush` (a calm teal) in both themes, with
  precedence search current match > playing > search match > hover.
- **Follow mode.** `IsFollowingPlayback` (default true), `IsBackToPlayingVisible`,
  `ResumeFollowingCommand`, `PauseFollowing()`. Code-behind only turns `PlayingRowChanged` into a
  scroll (the row is left alone if already fully visible, else placed about a third of the way down,
  with one retry after layout settles) and real wheel / scrollbar / PageUp-PageDown-arrow input into
  `PauseFollowing()`. A floating **Back to playing** pill appears while playing with following
  paused; clicking it, or a timestamp, resumes following.
- **Play during transcription.** Code review found nothing blocking it and a test now pins it:
  `PlayPauseCommand` stays executable while `Transcription.IsTranscribing` is true. The transcript
  still appears only when transcription finishes; there is no streaming.
- **Scroll-jump root cause: UNCONFIRMED.** Nothing in the code scrolls the list on a playback tick,
  and a headless reproduction did not find a jump. `TranscriptScrollTests` hosts the real
  `MainWindow` (real XAML, themes and view models over fakes) off-screen on an STA dispatcher, with
  a 600-segment transcript of variable-height wrapping paragraphs, the Speakers list, playback "playing", the
  view model's own 40 ms timer running and extra `RefreshLiveValues` ticks, and drives 80 real
  `MouseWheel` events through the list's `ScrollViewer`, once plain and once with a paragraph focus
  attempted (focus was requested, not confirmed). The offset never moved backwards. The
  test is kept as a regression guard, but it is a negative result, not a fix. What it did show: a
  large programmatic jump into rows the virtualizing panel has only estimated moves the offset by a
  further amount once those rows are measured (about 1,300 px on a 66,000 px extent, with no input at
  all), which the follow code compensates for with its one retry. That is the same panel behaviour
  that was suspect 1, but it happens paused too, and the owner reports only playing, so it is not
  shown to be the cause. To catch the real one, the code-behind now logs a Debug line (offsets only,
  never text) for any list scroll over 200 px, saying whether the app scrolled itself and whether
  playback was active; set the environment variable `WHISPERDESK_LOG_LEVEL=Debug` to include Debug
  lines in the log. Manual row **T12** asks the owner to reproduce with it.

Validation (2026-12-05): Release x64 build 0 warnings, 0 errors; 503 tests passed, 0 failed, 0
skipped (about 30 new, in `TranscriptPlaybackFollowTests`, `TranscriptScrollTests` and two in
`MainWindowViewModelTests`). Controlled WPF startup/shutdown smoke test on the Release exe (XAML and
theme dictionaries changed): a live window titled `WhisperDesk`, `CloseMainWindow()` returned true
and the process exited with code 0, and the 11 log lines the run added had no Warning, Error or Fatal
entry. **Not seen on screen:** the highlight, the follow-scroll, the Back to playing button and the
absence of the jump were never viewed by the assistant, which cannot see the GUI; manual row **T12 is
NOT RUN**. The headless window test exercises layout and scrolling for real but is not a substitute
for the owner watching it.

### MIT licence, third-party notices, new app icon (2026-12-08)

The owner chose the MIT License on 2026-12-08 while weighing a public repository (the repository is
still **private**; making it public is a separate owner step). Added `LICENSE` (MIT) and
`THIRD-PARTY-NOTICES.txt` (every bundled package and native runtime, the downloadable models, and the
full MIT and Apache-2.0 texts); both ship beside the executable (`LICENSE.txt`,
`THIRD-PARTY-NOTICES.txt`, next to `Licenses\Inter-OFL.txt`) and so in the installer and portable ZIP.
The Settings > About licence line now says MIT. `LicenseFilesTests` guards the files and their
`Content` items. No dependency or model licence conflicts with MIT: all are MIT, Apache-2.0 or OFL.
Before going public, the owner should know that 42 older commits carry a personal email address as
author and that the updater docs assume a private releases feed (a public repo would let the
updater drop its token).

The application icon was redrawn to match the redesign: the title bar's app mark (four rounded
level bars, two white and two soft violet) on a rounded `#5B50D6` tile, at 16, 20, 24, 32, 40, 48,
64 and 256 px, with frames up to 48 px snapped to whole pixels. `tools/WhisperDesk.IconGenerator`
draws it and gained `--preview <dir>` (each frame plus a magnified sheet on light and dark grounds).

The leftover `work/0.6-device-fixes` branch and its `WhisperDesk-work` worktree were deleted (local
and origin): it was a backport of main's device-switching commits onto `v0.6.0-beta.1`, never tagged,
and its one unique commit only re-pointed the device row at the pre-redesign brushes.

Validation (2026-12-08): Release x64 build 0 warnings, 0 errors; 853 tests passed, 0 failed, 0
skipped on two consecutive runs. The first run had one failure,
`PlaybackServiceTests.DeviceInvalidated_RebuildsPlayerOnCurrentDevice_KeepsPositionAndStaysPaused`,
thrown from `TemporaryDirectory.Dispose` (temp-folder delete), which did not recur; treat it as a
possible file-lock flake. Controlled startup/shutdown smoke test on the fresh Release exe: a live
window titled `WhisperDesk`, `CloseMainWindow()`, exit code 0, no Error/Fatal log lines; the exe's
embedded icon is the new violet tile, and `LICENSE.txt` / `THIRD-PARTY-NOTICES.txt` are in the output.
**Not seen:** the icon on the owner's taskbar, Start menu and installer at real DPI scales.

### Close to the system tray (2026-12-08)

Plan: `docs/tray-plan.md` (owner-settled; implemented as written). Closing the main window (X, Alt+F4,
taskbar Close) now always cancels the close and hides the window to the notification area; a running
recording keeps recording, and no notification of any kind is shown. A WinForms `NotifyIcon`
(`UseWindowsForms` in the App csproj; part of the self-contained WindowsDesktop framework, so no new
package) shows a microphone glyph (`U+E720`, Segoe Fluent Icons, then Segoe MDL2 Assets, then a drawn
capsule-and-stand) rendered by `TrayIconRenderer` in the colour the taskbar needs
(`SystemUsesLightTheme`) and re-rendered on `UserPreferenceChanged`. Menu: **Open WhisperDesk**
(bold, also left-click and double-click) and **Quit WhisperDesk**. The global
`System.Windows.Forms`/`System.Drawing` usings are removed in the csproj; only the tray files name those
types, fully qualified. `WFO0003` (WinForms high-DPI manifest advice) is suppressed because the WPF app
keeps PerMonitorV2 in `app.manifest`.

- `IAppLifetime`/`AppLifetime`: the one owner of "really exiting". `RequestExit()` (tray Quit, `--quit`)
  sets the flag and closes the main window so `MainWindow.OnClosing` runs the existing controlled
  `MainWindowViewModel.ShutdownAsync`; `MarkExiting()` (Windows `SessionEnding`, the updater just before
  `Shutdown()`) sets the flag only. `OnClosing` also ignores a second close while a shutdown is already
  running, and uses the last visible placement when the window is hidden at quit.
- `MainWindow.ShowFromTray()` shows, un-minimises, activates and tells the view model; the second-launch
  activation path now calls it, so launching WhisperDesk again restores a hidden window.
- `MainWindowViewModel.IsHiddenToTray`/`SetHiddenToTray`: while hidden, `InputMonitorPolicy.Decide`'s
  renamed `isWindowAway` argument is true, so the idle meters stop and the microphone is released. The
  recording pipeline is untouched.
- `--quit` (`CommandLine.IsQuit`, case-insensitive, only that spelling): signals the named event
  `WhisperDesk.Quit.v1` if a running instance holds the single-instance mutex, then exits without
  starting anything; the running instance's listener thread waits on the activate and quit events.
- The installer is unchanged: Inno's `AppMutex` makes Setup/uninstall ask the user to close WhisperDesk,
  and with this change the answer is **Quit** in the tray.

Tests (873 total, from 853: +20): `InputMonitorPolicy` away cases and a hidden-to-tray view-model test,
`TrayIconRendererTests` (sizes 16/20/24/32 in both taskbar modes, opaque ink, transparent corners, ink
colour; no font dependency), `AppLifetimeTests`, `CommandLineTests`. No test shows a `NotifyIcon`.
`TranscriptScrollTests` passes a new `AppLifetime` to `MainWindow`.

Validation (2026-12-08): Release x64 build 0 warnings, 0 errors; 873 passed, 0 failed, 0 skipped.
Smoke test on the Release exe: window titled `WhisperDesk`; `CloseMainWindow()` left the process
running with no main window; a second launch exited with code 0 and the first window returned;
`--quit` exited the original with code 0; the day's log had no Error/Fatal lines for the run.
**NOT RUN:** the icon's look in the real tray at real DPI, overflow placement, recording continuing
for minutes while hidden on hardware, sign-out while recording, and an installer upgrade with the app in
the tray (manual rows D3-D5).

### Test Mic, microphone fallback, tag manager, installed-only model list (2026-12-09, released in `0.8.0-beta.1`)

Owner requests after `0.7.0-beta.1`, built by two Sonnet agents and reviewed on Opus:

- **Test Mic.** `InputMonitorPolicy.Decide` takes `microphoneTestActive`; the idle microphone meter
  runs only while `MainWindowViewModel.IsMicTestActive` is on (never persisted). It ends after
  `MicTestDuration` (30 s, read from an injectable `TimeProvider` in `RefreshLiveValues`), or when the
  setup view hides, the window is minimised/hidden to the tray, a recording starts, or no usable
  microphone is selected. The computer-audio meter is unchanged.
- **Microphone fallback.** `IAudioDeviceService.GetDefaultMicrophoneIdAsync` (Console role).
  `DeviceSelectionResolver.ResolveMicrophone` replaces a missing saved microphone with the Windows
  default, else the first microphone, else None, and the replacement is saved at once (owner's
  choice: it does not switch back when the old device returns). A None fallback is deliberately not
  saved, so a later run with a microphone connected picks one up. The selection notice moved out of
  `NoticeBanners` into `SelectionNoticeBanner` (recorder screen only, × to dismiss, cleared by a manual
  device pick).
- **Tag manager.** `RecordingTags.Rename`/`Remove` (pure, case-insensitive, order-keeping, merge on
  collision); Settings section `Tags` (`TagManagerItemViewModel`) applies them through `SetTagsAsync`
  per recording, continuing past a failed save and reporting the count; delete is confirmed via
  `IDesktopDialogService.ConfirmTagDelete`. A renamed selected filter chip stays selected.
- **Installed-only model list.** `TranscriptionViewModel.InstalledModels` and `CardModel` feed the
  recording card's combo; `EnsureInstalledSelection` falls back to the saved default if installed,
  else the first installed model, without overwriting `DefaultModel`, which is what Settings saves.
  The Settings model manager still lists every model.

Validation: Release x64 build 0 warnings; 905/905 tests passed; Release smoke test (window, hide to
tray, relaunch, `--quit` exit 0, no Error/Fatal log lines). **NOT RUN:** manual rows S11, T13, L4 and
the updated R7; nobody has looked at the new controls on screen or tested the default-device lookup
on hardware.

### Code-review fixes (2026-12-09, after 0.8.0-beta.1)

A whole-repo review found five issues; all are fixed with minimal edits:

- **3-hour cap.** A WAV data chunk cannot exceed 4 GiB (about 3 h 06 min of 48 kHz stereo float),
  and NAudio throws past it. `RealtimeSourceWriter.MaxDuration` (3 h) now auto-stops a recording
  through the same path as the no-source stop (`RecordingService.MaxDurationStopIssue`), and media
  imports longer than 3 h fail with a clear "longer than 3 hours" message.
- **Pump failure is no longer silent.** A writer exception (for example a full disk) is logged,
  reported, and auto-stops the recording (`WriteFailureStopIssue`). Stop cleanup closes every
  source's file and recorder in its own try/catch. A recording whose finalization fails is saved
  as `Stopping`, not `Error`, so startup recovery repairs and remixes it on the next launch.
- **No recording while a transcription is busy.** `CanRecord` now requires `!Transcription.IsBusy`,
  so a cancelled transcription must finish unwinding before capture can start.
- **Search index updates are serialized.** `TranscriptSearchIndex` runs full and single-recording
  refreshes behind one semaphore (and is now `IDisposable`).
- The last unobserved `DisposeAsync` in `PlaybackService` is now observed and logged.

Validation: Release x64 build 0 warnings; 907/907 tests passed (2 new: the max-duration stop and
`CanRecord` while transcribing); Release smoke test passed. **NOT RUN:** a real 3-hour recording, a
real disk-full recording, and the next-launch recovery of a failed finalization on hardware.

### 0.9.0-beta.1 feature batch (2026-12-09)

Owner-approved plan: `docs/next-features-plan.md`. Built in five stages by subagents, each reviewed,
built and tested before its commit: `c9fb91e` (token-free updates, tray Start/Stop, global hotkeys
via `RegisterHotKey` on the main `HwndSource`), `5fc5307` (markers), `9090b22` (FLAC compression
of recordings older than 14 days through the Windows Media Foundation FLAC encoder, verified
sample by sample before the WAV is deleted), `c363a1f` (batch transcription queue on a shared
`TranscriptionJobRunner`; recording pre-empts queued work and waits for abandoned diarization
chunks), `e4440db` (remembered voices: in-memory diarization centroids, `voices.json`, greedy
cosine matching at 0.6).

Validation: Release x64 build 0 warnings; 1069/1069 tests passed (four consecutive runs; the stage 5
agent saw one unidentified failure in one of its four runs, not reproduced). Release smoke tests
passed with compression switched off so the owner's recordings were not converted. **NOT RUN:**
real hotkey delivery, every new screen on display, a real FLAC pass over the owner's 7 qualifying
recordings (they will convert on first launch of 0.9.0), a real queued Whisper run and its
pre-emption, the remembered-voice threshold on real voices. Rows U3, H1, H2, K1, C1, Q1, V1 in
`docs/manual-test-plan.md`.

Release: tag `v0.9.0-beta.1` (commit `a1611b4`), workflow run 48402918608 succeeded and auto-published
the prerelease with `WhisperDesk-Setup-0.9.0-beta.1.exe` (70,182,342 bytes),
`WhisperDesk-0.9.0-beta.1-win-x64-portable.zip` (113,170,636 bytes) and `SHA256SUMS.txt`. Nothing was
downloaded, installed or launched from the release.

Known limitation: starting a recording from the hotkey or tray while an opened transcript has
unsaved edits discards them (the same as switching recordings).

## What currently works

- Active microphone and render endpoint enumeration; visible-window process enumeration.
- Microphone-only, all-system-loopback, process-tree-loopback, and simultaneous source setup paths.
- Explicit `Idle`, `Preparing`, `Recording`, `Stopping`, `Completed`, `Error` state machine.
- Wall-clock-paced, bounded, incremental 48 kHz stereo float source writers with silence padding and matching stop frame counts.
- Source-preserving `mic.wav`/`computer.wav`, conservative streamed `mix.wav`, metadata, local logs, settings, history, and asynchronous playback/seek.
- Post-stop model selection, user-triggered download/removal, language selection, transcription, cancellation, persisted transcript status.
- Bundled Vulkan acceleration with CPU fallback, optional per-user CUDA 13 pack management, configurable GPU device index/thread count, and truthful loaded-runtime status.
- Expanded model rows with sizes, install state, recommendations, Large v3 Turbo, and curated Q5_0 variants.
- Authenticated private-repository update checks and installer downloads with DPAPI-protected credentials, SemVer ordering, SHA-256 verification, and opt-in startup checks.
- Transcript viewer: a dedicated full-height, full-width Transcript tab (`Ctrl+T`) alongside the Recording tab, with a centred reading column, colour-coded speaker labels, adjustable font size and timestamp visibility (both persisted), click-to-seek, in-place editing with save, search/navigate with scroll-into-view, copy (timestamped/plain), and export to Text/Markdown/SRT/VTT/JSON — all wired into the WPF UI.
- Transcript editing: editable paragraphs in the reading (Speakers) view as well as the Segments rows, plus case-insensitive find/replace (**Replace**, **Replace all**, empty replacement to redact) in the Transcript toolbar. Edits are kept with **Save edits**, write only each segment's `text`, and leave `originalText`, segment timings, speaker ids, and the audio files untouched.
- Recording library: name search, newest/oldest sort, per-recording transcription-status label, rename, confirmed delete, and WAV/MP3/MP4/M4A/MOV/AAC/WMA/FLAC import — all wired into the WPF UI.
- Startup crash recovery: interrupted recordings are header-repaired, re-mixed, finalized, and shown with a **Recovered** chip.
- Settings screen: default model/language/sort/export-format, optional auto-transcription, storage-folder shortcuts, copy-diagnostics, and About.
- Shell: application icon, PerMonitorV2 DPI, single-instance guard, keyboard shortcuts, remembered window placement, and a microphone-glyph tray icon (closing the window always hides to the tray and recording continues; Open/Quit menu; `--quit` switch).
- Release automation: a `v*` tag builds and tests its exact commit, packages checksummed installer/portable assets, and auto-publishes through GitHub Releases; manual dispatch exercises the same path without publishing.
- Acceptance-gate tooling: objective recording verification, privacy-limited evidence collection, and a commit-tied markdown record are ready for a human operator.
- Local, offline speaker identification (sherpa-onnx) on the computer/imported track after Whisper, chunk-parallel across the configured thread count and promptly cancellable, with editable speaker names, a speaker-grouped paragraph view alongside the existing segment view, per-segment reassignment, and speaker-aware exports/copy — all wired into the WPF UI.
- Free-form recording tags (add/remove chips on the completed-recording card, persisted in `recording.json`) and any-of tag filter chips in the library sidebar; a universal library search that matches recording names or transcript text, showing a match count and snippet per row and carrying the query into the transcript view's highlight/Prev/Next/seek when a hit is opened, backed by an in-memory, fingerprint-invalidated transcript search index that is never persisted.
- Silence-gated transcription: an optional, explicitly downloaded Silero VAD model (download/remove buttons on the completed-recording transcription card) detects speech regions ahead of Whisper, which then processes only those regions with `.WithNoContext()`; a pure post-filter afterward drops stub/duplicate/repeated/silence-hallucination segments (the last only where the VAD confirmed no speech). Ungated whole-track transcription remains the fallback, with a status message, when the model is not installed.

## What has actually been tested

- Environment: Windows NT 10.0 build 26200, x64; .NET SDK 10.0.401.
- Latest Release x64 solution build: 0 warnings, 0 errors (now also `-warnaserror` locally via `Directory.Build.props`).
- Latest test run: 873 passed, 0 failed, 0 skipped (2026-12-08, after the close-to-tray work; 853 before it, after the MIT licence and icon change; one possible file-lock flake on an earlier run, see that section). Before that: 503 passed (2026-12-05, after the transcript-follows-playback work; 459 on 2026-12-04 after the device-switching work, and the earlier history follows). Before that: 363 passed, 0 failed, 0 skipped (rerun 2026-11-25 after the transcript-editing /
  find-and-replace feature; 339 before it, +24 - see that section above. Before that, 339 after the multi-channel capture
  fold-down fix; 320 before it, +19 - see that section above. Before that, 320 after checkpoint 10's silence
  detection/cleanup; 290 before it, +30 — see that section above for names. Before that, 290 passed
  after the transcript reading tab feature; 280 before it, +10. Before that, 280 passed after the
  diarized-speaker-id fix and the speaker-rename hang fix; 275 before those fixes, +4 `EnsureConsistent`
  tests, +1 rename-refreshes-in-place test).
- Tests cover state transitions; storage/settings; format conversion; a deterministic 60-second separated timeline; conservative mixing; transcript schema/serialization/corruption/status-probe; merge ordering/overlap/missing sources; model state/catalog/recommendations and download races; preprocessing/source preservation/cancellation; all transcript export formats; managed WAV and generated MP3 import; MP4 audio extraction without a managed video copy; recording rename/delete; interrupted-recording discovery and recovery; library search/sort; `TranscriptionViewModel`/`MainWindowViewModel`; acceleration backend order/thread selection/native-log filtering; CUDA pack hash/extraction/path safety/cleanup/version pin; SemVer parsing and §11 prerelease ordering; authenticated update selection/filtering/error handling; installer asset/hash verification and mismatch cleanup; DPAPI credential round-trip/overwrite/clear; settings/diagnostics credential exclusion; installer mutex/version safeguards; and the acceptance scripts against synthetic fixtures.
- `v0.5.1-beta.1` release workflow run 44127764477 succeeded in 4m32s from commit 6a35bf2 and
  auto-published the private prerelease with all three expected assets:
  `WhisperDesk-Setup-0.5.1-beta.1.exe` (69,505,226 bytes),
  `WhisperDesk-0.5.1-beta.1-win-x64-portable.zip` (111,915,800 bytes), and `SHA256SUMS.txt`. Both
  manifest hashes match the SHA-256 digests GitHub stores for the uploaded assets. Nothing was
  downloaded in full, installed, or launched from this release, and no acceptance row was run
  against it.
- Checkpoint-6 script exercise against ignored synthetic recordings: healthy verifier exit 0, deliberately silent enabled-source verifier exit 1, evidence collector exit 0. These were synthetic fixtures only; no real recording or model was available.
- Controlled WPF smoke test (checkpoint 3, Release exe): a live `WhisperDesk` main window, the settings pane opened and closed via UI Automation, a second launch exited immediately while the first stayed alive (single-instance guard), the first closed cleanly via `CloseMainWindow()` (exit code 0), and today's `whisperdesk-*.jsonl` had no `Error`/`Fatal` entries.
- Checkpoint-4 packaging: self-contained publish 210,589,835 bytes (200.83 MiB), portable ZIP 85,003,706 bytes (81.07 MiB), and unsigned Setup executable 58,661,099 bytes (55.94 MiB). The publish-time native Whisper loader probe succeeded, and the published executable opened a live `WhisperDesk` window and closed cleanly with no current Error/Fatal log entries. Native computer-use support was unavailable, so the Settings-pane click was not repeated against the published layout.
- Earlier packaging validation (pre-review): Release x64 build completed with 0 warnings and 0 errors; all tests passed. An empirical NAudio 3.1.0 probe on the application TFM successfully started Media Foundation, encoded and decoded MP3, and encoded and decoded an audio-only MP4. The publish-time packaged-app probe loaded `Vulkan`. The self-contained publish measured 270,675,618 bytes (258.14 MiB), the portable ZIP 103,278,576 bytes (98.49 MiB), and the unsigned Setup executable 64,305,197 bytes (61.33 MiB). Controlled published-app startup/shutdown tests opened a live `WhisperDesk` window, closed with exit code 0, and produced 0 new Error/Fatal log entries.

Not tested: the real tag-triggered publishing path, installer lifecycle or user-data survival, portable launch on a clean machine without the .NET Desktop Runtime, actual recording packets, microphone capture, system/process audio capture, long synchronization, playback through speakers, a real kill-mid-recording recovery run, real-world MP3/MP4 import, visual confirmation/screenshots of open dropdowns and live keyboard navigation (native app automation was unavailable in the validation environment), native CPU/GPU inference, transcription cancellation during real inference, a real CUDA-pack download/install/remove cycle, Vulkan adapter switching, the authenticated update round-trip/silent upgrade, or the silence-detection model download/re-transcription check against the owner's real 2026-09-14 recording, or capture from a four-channel/surround device (the stereo fold-down added on 2026-11-17 is covered by unit tests only). See the checkpoint 8 section above for what the real speaker-model download and diarization check against a real recording actually covered.

## Known bugs and limitations

- While the recorder (setup) screen is visible, WhisperDesk opens the selected microphone and computer-audio source read-only to draw the idle level meters (`InputLevelMonitor`; nothing is written to disk). Windows therefore shows its microphone-in-use indicator while that screen is open. The meters stop, and their captures are released, before a recording opens its own captures, whenever the window is minimised, and whenever another view is showing. Real-hardware metering and the indicator itself have not been verified headlessly.

- Media import uses the codecs available through Windows Media Foundation. Automated generated MP3 and audio-only MP4 fixtures exercise the real encoder/decoder path, but real-world files and Windows N behavior remain manual acceptance items; Windows N may require the Media Feature Pack.
- No Whisper model was downloaded; native CPU/GPU inference and actual model progress are unvalidated. Download progress may honestly remain indeterminate when the response stream exposes no total length.
- The packaged native probe loaded Vulkan on this machine, but no real audio was transcribed. GPU device-index switching and CUDA operation remain unvalidated; the CUDA Toolkit is not installed on this machine.
- The updater is covered against deterministic fake HTTP responses only. No real GitHub token was saved and no private release check, asset download, or installer handoff was performed.
- Real hardware capture and long-duration synchronization are not tested in this environment. Do not claim they pass.
- No device reporting more than two capture channels was available here, so `CaptureChannelDownmixer` is validated against synthetic packets only. Whether the owner's four-channel work-laptop microphone array now records successfully is unverified.
- Crash recovery (`WavHeaderRepair` + `RecordingRecoveryService`) is covered by automated tests but has not been exercised against a real process kill mid-capture in this environment.
- The single-instance guard and window-placement restore are exercised only by the automated smoke test, not across a reboot or a physically disconnected monitor.
- Release automation exists and its manual dry-run path completed successfully. The real release tag and permanent release assets do not exist yet; the tag-triggered publishing path remains unexercised until acceptance testing passes.
- Startup logging uses `AssemblyInformationalVersion`, so prerelease text and source revision are retained.
- Current Whisper.net documentation should be rechecked for Windows 10 CPU-runtime support during release validation; recording itself targets Windows 10 build 19041+.
- Source builds remain framework-dependent, while checkpoint-4 release artifacts are self-contained. A clean-machine launch without an installed .NET Desktop Runtime is still a required manual test.
- No silence-detection model was downloaded and no real recording was re-transcribed through it in this environment; the VAD gating, region building, and cleanup rules are covered by unit tests against synthetic data only. Whether the gating and cleanup actually eliminate the owner's observed hallucination patterns on the real 2026-09-14 recording is unvalidated.

- The transcript-follows-playback feature and its unconfirmed scroll-jump fix have not been viewed on screen (row T12 is NOT RUN). Whether the owner's "snaps back to the top while scrolling during playback" report is fixed is unknown: the cause was not reproduced.

## Important technical decisions and rationale

- Shared wall-clock pacing is used instead of appending capture callbacks or trusting every driver QPC timestamp; loopback silence otherwise collapses timelines and driver timestamps can be inconsistent.
- Both source WAVs use one 48 kHz stereo float timeline for straightforward alignment/playback and later independent transcription.
- Buffers are bounded and WAVs are written/flushed incrementally so memory does not scale with recording length and prior data is recoverable.
- Whisper never competes with capture. The engine checks recording state before loading the model.
- Original source WAVs are immutable during transcription. Temporary 16 kHz mono PCM files are disposable preprocessing products.
- Microphone and computer tracks are transcribed sequentially, not concurrently, to control CPU/RAM pressure.
- Segment overlap and original generated text are preserved for later editing/auditability.
- Imported audio files are copied byte-for-byte into managed recording storage; MP4/MOV video containers are decoded from the user-owned original without copying the video, and user originals are never overwritten.
- Imported recordings are transcribed from their normalized `mix.wav`, keeping container/codec handling inside `RecordingImportService` and giving audio-only video imports the same transcription path as managed audio imports.
- Version is centralized in MSBuild and the project remains beta because hardware/manual validation is incomplete.
- `RecordingLibraryQuery` lives in `WhisperDesk.Core` (no WPF/NAudio dependency) so search/sort logic is testable the same way as `DeviceSelectionResolver`, and `MainWindowViewModel` re-applies it in memory instead of re-reading the recordings directory on every keystroke.
- `ITranscriptRepository.TryGetStatusAsync` reads only `schemaVersion`/`status` via `JsonDocument` so the recording library can show a status label for every row without deserializing every transcript's full segment list.
- Deleting a recording first calls the now-public `IPlaybackService.CloseAsync()` so an open `mix.wav` playback handle cannot block the delete with a sharing violation.
- Crash recovery reuses `SynchronizedMixWriter` verbatim rather than adding a second mixing path, and uses `targetFrames = max(micFrames, computerFrames)` so the longer track survives intact and the shorter is silence-padded — matching the capture pipeline's existing philosophy.
- The settings screen is a fourth boolean-visibility pane, not a new `Window`, to avoid `Window`/DI/dialog-ownership wiring and stay testable through the existing ViewModel fixture.
- The transcript export format is persisted as a string, mirroring `TranscriptionModel`/`TranscriptionLanguage`, so `WhisperDesk.Core` never references `WhisperDesk.Transcription`.
- The application icon is the one committed binary; `tools/WhisperDesk.IconGenerator` (outside `WhisperDesk.sln`) regenerates it reproducibly from in-box WPF imaging with no NuGet dependency.
- `SpeakerAssigner` takes diarization spans and a plain `Func<int, string>` cluster-to-id mapper rather than depending on sherpa-onnx types, so segment-to-speaker attribution is unit-testable without native models; the engine supplies a small closure that numbers clusters by order of first appearance.
- `TranscriptSpeakers.EnsureConsistent` is the single place that repairs dangling/missing `SpeakerId` values and creates default speakers, so both a freshly generated transcript and a loaded version-1 file converge on the same shape before the UI or an export ever sees it.
- Speaker names are stored on `Transcript.Speakers`, not duplicated per segment, so renaming a speaker is an O(1) write that every segment/turn picks up by id lookup.
- Tags live directly on `RecordingMetadata`/`recording.json` rather than a separate tag registry file or database, so tagging needs no new persistence mechanism, deleting a recording deletes its tags for free, and the tag vocabulary (union of existing tags plus seeded suggestions) is derived, not synchronized.
- The transcript search index is in-memory and fingerprint-invalidated instead of a persisted engine like SQLite FTS: at personal-library scale (a home user's recordings, not a shared archive) an embedded full-text database is a native dependency and an extra file to keep consistent for no measurable benefit, while re-reading only changed `transcript.json` files on each refresh is cheap and trivially never goes stale. SQLite FTS is the documented upgrade path if a library ever exceeds a few thousand recordings.
- Tag filtering is any-of (OR) rather than all-of (AND) because tags describe independent facets of a recording (kind, project, person) that a user is more likely to want to browse by any matching facet than to require every selected facet simultaneously; `RecordingLibraryQuery`'s tag parameter is a single line away from AND semantics if the owner later prefers that.
- The silence-detection model is a separate optional download from the speaker models, matching the plan's "same pattern as speaker models" guidance, rather than folded into the Whisper model catalog, because it gates transcription itself (a pipeline behavior) rather than selecting a transcription engine variant; `ISpeechModelManager`/`ISpeechDetector` depend only on `WhisperDesk.Transcription.Models`, keeping the engine's speech-detection dependency as narrow as its speaker-diarization one.
- The VAD gate always runs the whole preprocessed track through `WhisperVadFactory` up front (not incrementally per chunk) because the model and its native call are inexpensive relative to Whisper itself, and a single pass keeps `SpeechRegions.Build` a pure function over one complete span list instead of a streaming/stateful one.
- `TranscriptCleaner.Clean` runs before `SpeakerAssigner.Assign`, not after, so a hallucinated segment can never receive a speaker id or shift `computer-N`/`imported-N` numbering for real segments that follow it — the same reasoning that already governs where stub/duplicate filtering happens relative to diarization.
- The silence-phrase blocklist only fires where VAD spans exist and none overlap the segment, rather than by text pattern alone, specifically because the owner's own evidence includes a recording where "Thank you" needed to be both removed (during 3 minutes of digital silence) and kept (spoken once mid-recording); text alone cannot distinguish these, but VAD-confirmed silence can.

## Exact next milestone

`0.9.0-beta.1` is released with rows U3, H1-H2, K1, C1, Q1 and V1 NOT RUN; the owner will run the checks later and fix issues as they appear. The earlier notes below still apply.

There are two live tracks. The **active development work** is the UI redesign, now code-complete
twice over: the restyle (`docs/redesign-theme-plan.md`) and the mock-fidelity rebuild
(`docs/redesign-mock-fidelity-plan.md`, stages A-E). What remains is the owner's on-screen review,
rows **R1-R12**; R6-R12 (title bar, idle meters, waveform, speed, identify again, editing/view
original/split, side-by-side with the mocks) were added on 2026-12-08 and are all NOT RUN. The
earlier stage 6 rows: `docs/manual-test-plan.md` gained a "Theme and appearance" section
with rows **R1-R5** (each theme setting starts clean with no first-paint flash; a theme switch with
a transcript open and during a live recording, verified not to interrupt capture; a Windows theme
change reaching a running app on `Follow Windows`; 125 %/150 % scaling on both themes including the
minimum window width; and the two hard-to-see states, the Recovered chip and an in-progress
download). All five are **NOT RUN**, and running them is the owner's: it needs eyes on both themes,
especially the transcript tab with a real transcript in it, which no automated check reaches. The
redesign does not ship until a
version bump, a `CHANGELOG.md` entry, and a tag; a theme change touches every pane at once with no
automated UI coverage behind it, so waiving the manual gate for it is a different risk from waiving
it for the earlier, narrower changes.

The second track is unchanged and is evidence, not code. Run the consolidated human gate in `docs/manual-test-plan.md` and fill `docs/acceptance/0.5.1-beta.1.md` (which supersedes `0.5.0-beta.1.md` and covers checkpoints 7, 8, 8b, 9, and 10 plus row S6). Two checks are specifically owed: row **S6** on the owner's four-channel work-laptop microphone array, which is the only real proof of the 0.5.1 fold-down fix, and the checkpoint 10 real-model check — download the silence-detection model in-app, re-transcribe the owner's real 2026-09-14 recording, and compare segment/repeat counts against the existing `transcript.json`. Neither substitutes for the full manual gate. Tags themselves no longer block on the gate: the owner waived it and authorized the existing tags. Any further tag still needs the owner's explicit authorization. Row **T11** (transcript editing and find/replace) is now part of `0.6.0-beta.1` and belongs to that version's gate record rather than `0.5.1-beta.1.md`. The same applies to the new theme rows **R1-R5**: they test the redesign, so they belong to the gate record of whatever version ships it, not to `0.5.1-beta.1.md`.

Two `0.6.0-beta.1` claims are specifically unverified. The speech-region packing speedup was derived
from the owner's work-laptop logs (`whisperdesk-20261124`: 85 microphone regions, 5.5 minutes of
speech, 14 minutes of wall time) and the arithmetic of Whisper's fixed 30-second window; no
before/after transcription was timed on real audio, and no check confirms that bridging up to 10
seconds of silence per region did not reintroduce hallucinated filler. The `1` speaker-count option
is unit-tested in `SpeakerClusterer` but has not been exercised end to end on a real
single-participant recording.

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
