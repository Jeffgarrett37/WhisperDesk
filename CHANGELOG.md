# Changelog

All notable user-visible changes to WhisperDesk are documented here.

## [Unreleased]

### Added

- Native x64 WPF recording interface for Windows 10 build 19041 and later.
- Selectable microphone, system-loopback endpoint, and per-process-loopback capture.
- Wall-clock-paced, source-separated WAV recording plus mixed playback audio.
- Incremental storage, structured metadata and logs, persistent device settings, playback, and recording history.
- Explicit, cancellable Whisper model management under the per-user application-data directory.
- Local post-recording transcription with non-destructive preprocessing, source labels, timestamp merging, partial-result handling, and persisted transcript data.
- A transcript viewer wired into the completed-recording view: click-to-seek timestamps, in-place segment editing with save, search with next/previous navigation, copy (with or without timestamps), and export to Text, Markdown, SRT, VTT, or JSON.
- Recording rename and confirmed delete, wired into the completed-recording view.
- Managed WAV/MP3 import (**Import audio…**) that copies the source file and builds a 48 kHz stereo float playback recording.
- Recording-library search by name, newest/oldest sorting, and a per-recording transcription-status label in the sidebar.
- Automatic crash recovery: a recording interrupted by a hard termination is repaired on the next launch (stale WAV headers fixed, `mix.wav` regenerated from the existing synchronized mixer), marked **Recovered** in the library, and reported with a one-line notice. Can be disabled in settings.
- A **Settings** screen (sidebar footer): default transcription model/language, automatic transcription after a recording finishes, default library sort order, default transcript export format, crash-recovery toggle, storage-folder shortcuts with **Open folder** buttons, a **Copy diagnostics** button, and an About section (version, OS, architecture, license status).
- Production packaging and release automation are planned for the first beta.

### Fixed

- `AutomaticallyTranscribeAfterRecording` is now actually honored — it was previously a persisted setting that nothing read. It only runs after a recording finishes and only when a model is already installed.
- Deleting a recording no longer races an in-flight transcription of it; delete now waits for the transcription to actually stop, and the Delete button disables while a transcription is running.
- Selecting a different recording, or starting a new recording, while a rename/delete/import was in progress could clobber the selection or throw; both are now blocked until the in-progress action finishes.
- Switching to a different recording while it was being transcribed could silently save the finished transcript into the wrong recording's folder; the transcript is now saved to (and the UI only updated for) the recording it was actually generated for.
- A malformed `transcript.json` (e.g. hand-edited) could previously throw an uncaught exception during startup and permanently disable live level-meter/playback polling for the session; such files are now tolerated the same way a missing or corrupt transcript already was.
- Editing a transcript segment with only a trailing space or newline is now correctly flagged as an edit instead of being silently discarded from the "edited" indicator.
- If saving a renamed recording's metadata failed, the in-memory name is no longer left desynchronized from disk in a way that blocked retrying the rename.
