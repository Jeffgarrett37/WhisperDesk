# WhisperDesk Agent Guide

Read this file and `PROJECT_STATUS.md` before modifying the repository. This file applies to the entire tree.

## Product boundary

WhisperDesk is a native x64 Windows recorder with optional local, post-recording transcription. Recording reliability and recoverability are the primary requirements.

- Never run Whisper, speech recognition, language detection, or other AI while audio capture is active.
- Do not add cloud transcription, accounts, telemetry, analytics, a local web server, Electron, or a WebView-based primary UI.
- Do not replace the working WASAPI recording pipeline merely for style or architectural preference.
- Preserve microphone and computer source separation and their shared real-world timeline.
- `0.9.0-beta.1` is released (`0.8.0-beta.1`, `0.7.0-beta.1`, `0.6.0-beta.1`, `0.5.1-beta.1` and `0.5.0-beta.1` before it). The consolidated real-hardware/manual acceptance gate remains unrun; the owner waived it on 2026-11-11 and authorized `0.5.1-beta.1` on 2026-11-17, `0.6.0-beta.1` on 2026-11-25, `0.7.0-beta.1` (the UI redesign and close-to-tray) on 2026-12-08, `0.8.0-beta.1` (Test Mic, microphone fallback, tag manager, installed-only model list) on 2026-12-09, and `0.9.0-beta.1` (global hotkeys, tray recording, markers, FLAC compression of old recordings, batch transcription queue, remembered voices, token-free updates; plan in `docs/next-features-plan.md`) on 2026-12-09 on the same terms.
- WhisperDesk is MIT-licensed (`LICENSE`, owner-authorized 2026-12-08). Keep `THIRD-PARTY-NOTICES.txt` current when a bundled package, native runtime, or downloadable model is added or changed.

## Architecture

- `WhisperDesk.Core` (`net10.0`) owns domain models, the recording state machine, settings, recording metadata, and storage paths/persistence. It has no WPF or NAudio dependency.
- `WhisperDesk.Audio` (`net10.0-windows10.0.19041.0`, x64) owns endpoint/process discovery, WASAPI capture, synchronization, incremental WAV writing, final mixing, playback, and managed audio/video import.
- `WhisperDesk.Transcription` (`net10.0-windows10.0.19041.0`, x64) owns model management, preprocessing, Whisper.net inference, transcript merge/persistence, and export formatting.
- `WhisperDesk.App` is the WPF/MVVM shell. ViewModels may coordinate services but capture, persistence, and inference implementation must stay out of code-behind.
- `WhisperDesk.Tests` contains audio-independent xUnit tests. Normal tests must not require audio hardware or download a Whisper model.

Dependency injection uses `Microsoft.Extensions.Hosting`. Local structured logs use Serilog JSON lines under `%LOCALAPPDATA%\WhisperDesk\Logs` and must never contain audio or transcript text.

## Audio decisions that must be preserved

- Use NAudio 3.1.0 modern APIs: `WasapiRecorder`, `WasapiRecorderBuilder`, `.WithLoopbackCapture()`, and `.WithProcessLoopback(...).BuildAsync()`.
- Do not reintroduce obsolete `WasapiLoopbackCapture` or record-all-then-filter process capture.
- Persisted working format is 48 kHz, stereo, 32-bit IEEE float.
- Each enabled source owns an NAudio.Extras `RealtimeCaptureMixer`/`CaptureMixerInput` with bounded buffering.
- `CaptureMixerInput` adapts only a matching channel count or mono-to-stereo, so a source wider than stereo (four-channel microphone arrays, surround loopback endpoints) must be folded down by `CaptureChannelDownmixer` before it reaches the mixer. Keep the mask-based surround weights unnormalised and the unmasked fallback averaged; see `PROJECT_STATUS.md` for why.
- A shared `Stopwatch` paces both writers. Missing loopback packets become silence, so a 60-second session produces approximately 60-second source tracks.
- Do not base synchronization solely on WASAPI QPC timestamps; real drivers can report inconsistent packet timestamps.
- Capture callbacks must never wait on WPF. UI metering polls immutable progress at about 25 FPS.
- WAV data is written incrementally and flushed periodically. Do not buffer a whole recording in memory.
- Normal stop must stop/await captures before writer disposal, finalize both source timelines, create `mix.wav`, then save metadata.
- Mix two sources at conservative 0.5 gains; do not destroy `mic.wav` or `computer.wav`.

## Transcription decisions that must be preserved

- Stable packages are pinned centrally: Whisper.net 1.9.1 and `Whisper.net.Runtime` 1.9.1 CPU baseline; `org.k2fsa.sherpa.onnx` 1.13.8 for local speaker diarization.
- Models live under `%LOCALAPPDATA%\WhisperDesk\Models`; never commit or bundle them.
- Downloads are explicit, cancellable, stream into `.part`, and atomically rename only on success.
- Small.en is the default. Exposed stable model mappings are documented in `docs/transcription.md`.
- Preprocessing creates temporary 16 kHz mono PCM WAVs. It never modifies `mic.wav`, `computer.wav`, or `mix.wav`.
- Transcribe source tracks sequentially. Label microphone as `You` and loopback as `Computer`; imported audio uses `Imported`.
- Merge by shared start timestamp and preserve overlaps. Speaker identification is local sherpa-onnx (`org.k2fsa.sherpa.onnx` 1.13.8) clustering run after Whisper on the computer track and on imported audio; the microphone track is always the single speaker `You`. Never run it during capture.
- `transcript.json` schema version is 2; version-1 files are still readable (segments without `speakerId` map to their source's default speaker). Each segment preserves `OriginalText` separately from editable `Text`. Every editing
  path (segment rows, reading-view paragraphs, find/replace) writes `Text` only; `OriginalText` is
  never rewritten, and segment timings and speaker ids are never altered by an edit. Reading-view
  paragraph edits are distributed back over a turn's segments by
  `TranscriptTextEditing.ApplyTurnEdit`.
- Partial source failure may return a `Partial` transcript; cancellation must preserve any previously stored transcript.
- The Silero VAD silence-detection model is optional and downloaded only by explicit user action, like the Whisper and speaker models, under `Models\vad`. Never bundle it, never download it implicitly, and never gate it behind a setting: gating is always on when the model is installed, and ungated (whole-track) transcription is the fallback when it is not, with a status message explaining why.
- Whisper runs with `.WithNoContext()` so hallucinated text in one window can never condition the next window's decoding.
- The `TranscriptCleaner` silence-phrase blocklist may only drop a segment where the VAD confirmed no speech overlapped it; with no VAD spans available (model missing or detection failed) the blocklist must never apply, so a genuinely spoken "Thank you" is never deleted on text alone.

## Library decisions that must be preserved

- `recording.json` may contain a `tags` array (normalized by `RecordingTags`); the transcript search index is in-memory only and must never be persisted or logged.
- `recording.json` may contain a `markers` array; markers are kept in memory during capture and saved at stop (never written from capture callbacks).
- Track file names come from `recording.json` (`microphone.file`, `computerAudio.file`, `mixFile`), never hard-coded: completed recordings older than the configured age are compressed to FLAC by `RecordingCompressionService`, which encodes to `.part.flac`, verifies every sample, switches the metadata, and only then deletes the WAV. It runs only while idle and never touches imported originals.
- The batch transcription queue (`TranscriptionQueueService`) is in memory only and yields to recording: a recording request cancels and requeues the running item and waits for `CancellableSpeakerDiarization.WhenAbandonedWorkSettledAsync()` before capture starts.
- Remembered voices live in `%LOCALAPPDATA%\WhisperDesk\Voices\voices.json` (embeddings only, never audio, never logged). Speaker centroids are in-memory (`Transcript.SpeakerCentroids`, `[JsonIgnore]`); `transcript.json` stays schema 2. Auto-naming only renames default-named, non-microphone speakers.

## Repository and versioning rules

- `Directory.Build.props` is the only canonical application-version source. Do not duplicate a version string in UI, scripts, installer, or workflows.
- Package versions belong in `Directory.Packages.props`; use stable releases and verify APIs before coding.
- Do not commit `bin`, `obj`, `.dotnet`, `artifacts`, `dist`, models, recordings, logs, secrets, certificates, or `.part` files. The only permitted committed binaries are `src/WhisperDesk.App/Assets/whisperdesk.ico` (reproducible from `tools/WhisperDesk.IconGenerator`) and the four static Inter 4.1 TTFs (`Inter-Regular/Medium/SemiBold/Bold.ttf`) under `src/WhisperDesk.App/Assets/Fonts/`, which ship with their SIL OFL 1.1 notice `Inter-OFL.txt` (copied to `Licenses\` in the build and publish output). Use static TTFs, never the variable font, which WPF cannot drive.
- `.claude/` is user-owned: never commit or delete anything beneath it, and never run `git clean -fdx` or `git clean -fX` in this repository.
- The root ignores `/models/` and `/recordings/` only. Never broaden those patterns to `models/` or `recordings/`; Windows Git would hide legitimate `src/**/Models` source directories.
- Remote: `origin` is the public repository (made public 2026-12-08) `https://github.com/Jeffgarrett37/WhisperDesk` on branch `main`.
- The user authorized normal pushes of WhisperDesk commits and the eventual beta tag. Never force-push or rewrite published history.
- In the Codex sandbox, Git may require `git -c safe.directory=C:/Users/jeffg/Documents/Codex/WhisperDesk ...` because the sandbox identity differs from the folder owner.

## Code quality rules

- Nullable reference types and analyzers are enabled; Release builds should have zero warnings.
- Use cancellation tokens and async disposal for long-running I/O/native resources.
- No fire-and-forget tasks without observed exceptions. `async void` is allowed only for genuine WPF event handlers.
- Keep business logic out of `MainWindow.xaml.cs`.
- Prefer focused services/interfaces where they improve hardware-independent testing; avoid abstraction for its own sake.
- Preserve user changes and unrelated dirty-worktree content.

## Required validation

Run from repository root:

```powershell
.\.dotnet\dotnet.exe restore WhisperDesk.sln --property:Platform=x64
.\.dotnet\dotnet.exe build WhisperDesk.sln --configuration Release --no-restore --property:Platform=x64 --verbosity:minimal
.\.dotnet\dotnet.exe test WhisperDesk.sln --configuration Release --no-build --no-restore --property:Platform=x64 --verbosity:minimal
```

Before a checkpoint commit, also run `git diff --check`, inspect the full diff/status, and confirm no generated/user/private artifacts are staged. Run a controlled WPF startup/shutdown smoke test for DI or XAML changes: launch the Release exe and wait for the `WhisperDesk` window title; `CloseMainWindow()` now only hides to the tray, so confirm the process is still running with no main window; launch the exe again and confirm the window returns and the second process exits; run the exe with `--quit` and confirm the original exits with code 0; check today's log has no Error/Fatal lines. Never mark hardware/model/manual tests as passed unless actually performed.

## Current continuation point

Checkpoints 0–10 are complete. The owner explicitly authorized checkpoint 7 (`0.2.0-beta.1`: bundled Vulkan and optional CUDA 13 local transcription acceleration, an authenticated private-repository in-app updater, and an expanded in-app model manager), checkpoint 8 (`0.3.0-beta.1`: local sherpa-onnx speaker identification and a speaker-grouped transcript view), checkpoint 9 (`0.4.0-beta.1`: recording tags and universal transcript search), and checkpoint 10 (`0.5.0-beta.1`: silence-gated transcription and hallucination cleanup) ahead of the unrun `0.1.0-beta.1` gate. The consolidated gate in `docs/manual-test-plan.md` must cover all previously unrun rows plus checkpoints 7, 8, 9, and 10; complete `docs/acceptance/0.5.1-beta.1.md` (which supersedes `0.5.0-beta.1.md` and adds row S6 for capture devices wider than stereo). Tags no longer block on it: the owner waived the gate and authorized the `v0.5.0-beta.1`, `v0.5.1-beta.1`, and `v0.6.0-beta.1` tags.

**A UI redesign is on `main`, ahead of every tag, and is code-complete.** The owner asked for a
lighter, rounder look with no loss of functionality, violet accent, light and dark themes
(`docs/redesign-theme-plan.md`, stages 1-5), and then for the app to match the mocks exactly,
including the features they draw (`docs/redesign-mock-fidelity-plan.md`, stages A-E, all landed
2026-12-08 through `2e533b8`; that plan is authoritative for the current layout and lists its
deliberate deviations). What remains is the owner's on-screen review: manual rows R1-R12 in
`docs/manual-test-plan.md`, all NOT RUN. The redesign ships only with a version bump, a
`CHANGELOG.md` entry, and an owner-authorized tag.

Rules that follow from it, for any change touching the WPF layer:

- Colours live only in `src/WhisperDesk.App/Themes/Light.xaml` and `Dark.xaml`. Never write a
  literal hex value into `App.xaml`, `Controls.xaml`, or a view; add a key named for the role the
  colour plays and define it in **both** themes. `ThemeDictionaryTests` enforces this.
- Reference every theme brush with `{DynamicResource}`, never `{StaticResource}`. A
  `StaticResource` resolves once at load and will not follow a theme switch; this is also enforced
  by test.
- `App.xaml` merged dictionary index 0 is the active theme and is the slot the stage 5 switch
  replaces. Do not insert another dictionary before it.
- Run a WPF startup/shutdown smoke test for any resource-dictionary change: a missing or misspelled
  key is a runtime `XamlParseException`, not a build error.

The application icon at `src/WhisperDesk.App/Assets/whisperdesk.ico` is a deliberately committed binary (the bundled Inter fonts are the only others); regenerate the icon only with `tools/WhisperDesk.IconGenerator` (kept out of `WhisperDesk.sln` on purpose).
