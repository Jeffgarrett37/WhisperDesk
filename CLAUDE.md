# Claude Code Instructions

Before changing anything, read `AGENTS.md` and `PROJECT_STATUS.md` in full. They define the architecture, safety constraints, completed work, current partial milestone, exact validation commands, and continuation order.

Key rules:

- Preserve the working NAudio 3 WASAPI capture/synchronization pipeline; do not redesign it for preference.
- Whisper is local and post-recording only. Never load or run it during capture, and do not add cloud AI, telemetry, accounts, or live transcription.
- Keep source tracks separate and timeline-aligned; write audio incrementally with bounded memory.
- Keep MVVM/business logic out of WPF code-behind.
- Use `Directory.Build.props` as the sole version source and `Directory.Packages.props` for stable package pins.
- Never commit models, recordings, logs, generated binaries, secrets, certificates, or user data.
- Do not change `/models/` in `.gitignore` to `models/`; that would hide legitimate C# `Models` directories on Windows.
- Run the full Release x64 build and all tests with zero warnings before committing. Hardware/model tests must be reported truthfully.
- Checkpoints 0–10 are complete. The owner explicitly authorized checkpoint 7 (`0.2.0-beta.1`: local GPU acceleration, authenticated in-app updates, and the expanded model manager), checkpoint 8 (`0.3.0-beta.1`: local sherpa-onnx speaker identification and a speaker-grouped transcript view), checkpoint 9 (`0.4.0-beta.1`: recording tags and universal transcript search), and checkpoint 10 (`0.5.0-beta.1`: silence-gated transcription and hallucination cleanup) ahead of the unrun `0.1.0-beta.1` gate. Use the consolidated gate `docs/acceptance/0.5.1-beta.1.md` (superseding `0.5.0-beta.1.md`; it adds row S6 for capture devices wider than stereo). The owner waived that gate on 2026-11-11 and authorized the `v0.5.0-beta.1` tag, then the `v0.5.1-beta.1` tag on 2026-11-17 (the multi-channel capture fold-down fix) the `v0.6.0-beta.1` tag on 2026-11-25 (transcript editing, find/replace, the speech-region packing speedup, and the 1-speaker option), the `v0.7.0-beta.1` tag on 2026-12-08 (the UI redesign and close-to-tray, with rows R1-R12 and D3-D5 unrun), the `v0.8.0-beta.1` tag on 2026-12-09 (Test Mic, microphone fallback, tag manager, installed-only model list, with rows S11, T13, L4 and R7 unrun), and the `v0.9.0-beta.1` tag on 2026-12-09 (hotkeys, markers, FLAC compression, batch queue, remembered voices, token-free updates, with rows U3, H1-H2, K1, C1, Q1 and V1 unrun), so tags no longer block on it; the gate itself remains unrun.
