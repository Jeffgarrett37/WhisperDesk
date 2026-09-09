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
- Production packaging and release automation are planned for the first beta.
