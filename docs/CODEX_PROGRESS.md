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
