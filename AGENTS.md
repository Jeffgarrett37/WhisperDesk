# WhisperDesk Agent Guide

Read this file and `PROJECT_STATUS.md` before modifying the repository. This file applies to the entire tree.

## Product boundary

WhisperDesk is a native x64 Windows recorder with optional local, post-recording transcription. Recording reliability and recoverability are the primary requirements.

- Never run Whisper, speech recognition, language detection, or other AI while audio capture is active.
- Do not add cloud transcription, accounts, telemetry, analytics, a local web server, Electron, or a WebView-based primary UI.
- Do not replace the working WASAPI recording pipeline merely for style or architectural preference.
- Preserve microphone and computer source separation and their shared real-world timeline.
- The current release target is `0.1.0-beta.1` until real hardware/manual acceptance testing succeeds.
- Do not add an open-source license without explicit owner authorization.

## Architecture

- `WhisperDesk.Core` (`net10.0`) owns domain models, the recording state machine, settings, recording metadata, and storage paths/persistence. It has no WPF or NAudio dependency.
- `WhisperDesk.Audio` (`net10.0-windows10.0.19041.0`, x64) owns endpoint/process discovery, WASAPI capture, synchronization, incremental WAV writing, final mixing, playback, and managed WAV/MP3 import.
- `WhisperDesk.Transcription` (`net10.0-windows10.0.19041.0`, x64) owns model management, preprocessing, Whisper.net inference, transcript merge/persistence, and export formatting.
- `WhisperDesk.App` is the WPF/MVVM shell. ViewModels may coordinate services but capture, persistence, and inference implementation must stay out of code-behind.
- `WhisperDesk.Tests` contains audio-independent xUnit tests. Normal tests must not require audio hardware or download a Whisper model.

Dependency injection uses `Microsoft.Extensions.Hosting`. Local structured logs use Serilog JSON lines under `%LOCALAPPDATA%\WhisperDesk\Logs` and must never contain audio or transcript text.

## Audio decisions that must be preserved

- Use NAudio 3.1.0 modern APIs: `WasapiRecorder`, `WasapiRecorderBuilder`, `.WithLoopbackCapture()`, and `.WithProcessLoopback(...).BuildAsync()`.
- Do not reintroduce obsolete `WasapiLoopbackCapture` or record-all-then-filter process capture.
- Persisted working format is 48 kHz, stereo, 32-bit IEEE float.
- Each enabled source owns an NAudio.Extras `RealtimeCaptureMixer`/`CaptureMixerInput` with bounded buffering.
- A shared `Stopwatch` paces both writers. Missing loopback packets become silence, so a 60-second session produces approximately 60-second source tracks.
- Do not base synchronization solely on WASAPI QPC timestamps; real drivers can report inconsistent packet timestamps.
- Capture callbacks must never wait on WPF. UI metering polls immutable progress at about 25 FPS.
- WAV data is written incrementally and flushed periodically. Do not buffer a whole recording in memory.
- Normal stop must stop/await captures before writer disposal, finalize both source timelines, create `mix.wav`, then save metadata.
- Mix two sources at conservative 0.5 gains; do not destroy `mic.wav` or `computer.wav`.

## Transcription decisions that must be preserved

- Stable packages are pinned centrally: Whisper.net 1.9.1 and `Whisper.net.Runtime` 1.9.1 CPU baseline.
- Models live under `%LOCALAPPDATA%\WhisperDesk\Models`; never commit or bundle them.
- Downloads are explicit, cancellable, stream into `.part`, and atomically rename only on success.
- Small.en is the default. Exposed stable model mappings are documented in `docs/transcription.md`.
- Preprocessing creates temporary 16 kHz mono PCM WAVs. It never modifies `mic.wav`, `computer.wav`, or `mix.wav`.
- Transcribe source tracks sequentially. Label microphone as `You` and loopback as `Computer`; imported audio uses `Imported`.
- Merge by shared start timestamp and preserve overlaps. Do not invent diarization.
- `transcript.json` schema version is 1. Each segment preserves `OriginalText` separately from editable `Text`.
- Partial source failure may return a `Partial` transcript; cancellation must preserve any previously stored transcript.

## Repository and versioning rules

- `Directory.Build.props` is the only canonical application-version source. Do not duplicate a version string in UI, scripts, installer, or workflows.
- Package versions belong in `Directory.Packages.props`; use stable releases and verify APIs before coding.
- Do not commit `bin`, `obj`, `.dotnet`, `artifacts`, `dist`, models, recordings, logs, secrets, certificates, or `.part` files. The only permitted committed binary is `src/WhisperDesk.App/Assets/whisperdesk.ico`, reproducible from `tools/WhisperDesk.IconGenerator`.
- The root ignores `/models/` and `/recordings/` only. Never broaden those patterns to `models/` or `recordings/`; Windows Git would hide legitimate `src/**/Models` source directories.
- Remote: `origin` is the private repository `https://github.com/Jeffgarrett37/WhisperDesk` on branch `main`.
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

Before a checkpoint commit, also run `git diff --check`, inspect the full diff/status, and confirm no generated/user/private artifacts are staged. Run a controlled WPF startup/shutdown smoke test for DI or XAML changes. Never mark hardware/model/manual tests as passed unless actually performed.

## Current continuation point

Checkpoints 0, 1, 2, and 3 are complete. Read `PROJECT_STATUS.md` and `docs/CODEX_PROGRESS.md` for what checkpoint 3 delivered (startup crash recovery via `WavHeaderRepair` + `RecordingRecoveryService`, the settings/diagnostics/about pane, the wired auto-transcribe setting, the generated app icon, DPI awareness, the single-instance guard, keyboard shortcuts, and remembered window placement) and what remains untested (MP3 import, hardware capture, long synchronization, model download, real inference, a real kill-mid-recording recovery run). The next milestone is checkpoint 4 — self-contained publish and the Inno Setup installer — followed by checkpoints 5–7 (CI, release workflow, final beta validation and the tag). Do not start packaging, CI, or release work by skipping the status docs.

The application icon at `src/WhisperDesk.App/Assets/whisperdesk.ico` is the one deliberately committed binary; regenerate it only with `tools/WhisperDesk.IconGenerator` (kept out of `WhisperDesk.sln` on purpose).
