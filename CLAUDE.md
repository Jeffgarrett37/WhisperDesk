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
- Checkpoints 0–6 are complete. Next run the human beta gate in `docs/manual-test-plan.md`, complete its record under `docs/acceptance/`, and tag only if every blocking row passes; do not begin v0.2 work.
