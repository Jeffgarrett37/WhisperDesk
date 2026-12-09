# Changelog

All notable user-visible changes to WhisperDesk are documented here.

## [Unreleased]

## [0.9.0-beta.1] - 2026-12-09

Released with the manual acceptance gate unrun (owner-waived, as for 0.5.0 through 0.8.0). Rows
U3, H1-H2, K1, C1, Q1 and V1 are NOT RUN.

### Added

- **Global hotkeys**: Ctrl+Alt+R starts or stops a recording and Ctrl+Alt+M adds a marker, from
  any application and while WhisperDesk is in the tray. Change or turn them off in
  Settings → Shortcuts.
- **Start/Stop recording** and **Add marker** in the tray menu.
- **Markers**: drop them while recording (hotkey, Marker button or tray). They show as ticks on the
  waveform and as a list in the Transcript tab (click to seek, edit the label, delete), and are
  included in Markdown and JSON exports.
- **Compression of old recordings**: recordings older than 14 days (configurable in Settings →
  Storage, on by default) are converted to lossless FLAC in the background while the app is idle,
  roughly halving their size. Each file is verified sample by sample before its WAV is deleted.
- **Batch transcription**: Select in the library, then **Transcribe selected** or **Transcribe all
  untranscribed**; they run one at a time with the default model and language. Starting a
  recording pauses the queue and it resumes afterwards.
- **Remembered voices**: **Remember** on a named speaker saves a local voice fingerprint (no
  audio); later transcripts name that speaker automatically. Manage them in Settings → Voices.

### Changed

- Update checks no longer need a GitHub token (the repository is public); a saved token is still
  used if present.

### Fixed

- Recordings stop automatically at 3 hours instead of silently failing at about 3 h 06 min
  (the WAV size limit); imports longer than 3 hours give a clear message.
- If audio cannot be written (for example a full disk), the recording now stops with a warning,
  and a recording that fails to finalize is recovered on the next launch instead of disappearing.
- Recording can no longer start while a cancelled transcription is still winding down.
- A transcript edit no longer briefly drops out of library search during a library refresh.

## [0.8.0-beta.1] - 2026-12-09

Released with the manual acceptance gate unrun (owner-waived, as for 0.5.0 through 0.7.0). Rows
S11, T13, L4 and the updated R7 are NOT RUN.

### Added

- **Test Mic** on the recorder screen. The microphone meter no longer runs on its own (so Windows'
  microphone-in-use indicator stays off); press Test Mic to check the level. It stops after 30
  seconds, when you leave the recorder screen, minimise, or start recording.
- **Settings → Tags**: every tag with its recording count, with Rename (applied to every recording,
  merging into an existing tag of the same name) and Delete (removed from every recording, after a
  confirmation).

### Changed

- A saved microphone that is missing is replaced by the Windows default input (or the first
  microphone) and that becomes the saved choice, instead of an "unavailable" entry. The notice now
  says which device is used, shows only on the recorder screen, and can be dismissed.
- A recording's Model dropdown lists only downloaded models; with none downloaded it offers a
  **Download a model** link to Settings → Models.

## [0.7.0-beta.1] - 2026-12-08

Released with the manual acceptance gate unrun (owner-waived, as for 0.5.0 through 0.6.0). The
redesign's on-screen rows R1-R12 and the tray rows D3-D5 are NOT RUN.

### Added

- A redesigned interface: lighter, rounder surfaces with a violet accent, **Light**, **Dark** and
  **Follow Windows** themes (Settings; Light is the default), the bundled Inter typeface, and a custom
  title bar that keeps Windows 11 snap layouts.
- Idle input meters on the recorder screen show the selected microphone and computer audio before
  recording starts. Nothing is written; the meters stop before a recording opens its own capture.
- The completed-recording player shows the recording's waveform, with ±15 s skip buttons and
  pitch-preserving playback speeds.
- In the Transcript tab: click a paragraph to edit it, **Edited · view original** shows Whisper's
  wording, a speaker's paragraph can be split, and **Identify speakers again** re-runs only speaker
  identification on an existing transcript.
- While a recording plays, the paragraph being played is highlighted and the transcript scrolls along
  with it; scrolling by hand pauses that, and **Back to playing** resumes it.
- Settings is a list of sections, with a per-row model table (progress and Cancel) and toggle
  switches.

- Switch the microphone or computer-audio device while a recording is running: each source on the
  recording view shows its device and a **Switch…** picker. The same `mic.wav` / `computer.wav`
  continues, with silence for any gap. If the chosen microphone belongs to the same headset as an
  output device, one tick box moves computer audio to it as well.
- A device that disappears mid-recording (an unplugged or powered-off headset) now raises a persistent
  banner with the picker open, flashes the taskbar button once, and is reconnected automatically if the
  same device comes back and nothing else was picked. Previously the track silently recorded nothing
  until the recording was stopped by hand.
- A recording whose every source has been dead for five minutes stops itself and saves normally, with a
  note in the recording's issues; the banner counts down to it.
- WhisperDesk is now released under the MIT License. `LICENSE.txt` and `THIRD-PARTY-NOTICES.txt`
  (the licences of every bundled component and downloadable model) install beside the app.

- Closing the window now hides WhisperDesk to the notification area instead of exiting, and a running
  recording keeps recording. The tray icon is a microphone glyph (never a recording dot), and shows no
  notification when it hides. **Open WhisperDesk** or a click restores the window; **Quit WhisperDesk**
  exits through the usual controlled shutdown, finalising any recording. Launching WhisperDesk again
  restores a hidden window, and `WhisperDesk.App.exe --quit` asks a running copy to exit. The idle
  input meters stop while the window is hidden, so the microphone is released.

### Changed

- A new application icon in the redesign's style: the title bar's four-bar mark on a violet tile.
- Asking for exactly one speaker skips speaker identification altogether (it used to spend many
  minutes clustering only to put everything on one speaker), and needs no speaker models.

### Fixed

- Playback no longer dies when the output device changes (headset unplugged, default device
  switched): it pauses at the same position on the new device.
- A requested speaker who ends up with almost none of the speech (for example 19 s of a 30-minute
  recording) now produces the "only N of M speakers could be told apart" hint.
- Transcript rows and library rows line up with their columns again.

## [0.6.0-beta.1] - 2026-11-25

### Added

- Transcript editing in the reading view: a paragraph in the Transcript tab's **Speakers** view is
  now editable in place, not just the rows in the Segments view. An edit is committed when the
  paragraph loses focus and written back over the segments that produced it, so the segment
  timings, speaker attribution, and the generated `originalText` all survive a spelling fix or a
  redaction. **Save edits** persists the change to the recording's `transcript.json` exactly as
  before.
- A **1** option in the speaker-count dropdown. A recording with one other participant — a
  presentation, or a one-on-one where only the far end is on the computer track — previously had no
  way to say so: **Auto** tends to over-segment one real voice, and a requested count of 2 is
  honoured by splitting the track until two speakers exist. Picking **1** forces the whole diarized
  track onto a single speaker.
- Find and replace in the Transcript tab toolbar: a replacement box next to the search box with
  **Replace** (the current match) and **Replace all** (every match in the transcript). Matching is
  case-insensitive, and an empty replacement deletes the matched text, which is the quick way to
  redact a name or a number everywhere it occurs. Replacements are edits like any other: they are
  kept only once **Save edits** is chosen, and `originalText` is never rewritten.

### Changed

- Transcription of tracks made of many short utterances is substantially faster. Silence gating fed
  Whisper one region per utterance, and Whisper pads every call out to a full 30-second window, so a
  4-second region cost about what a 28-second one does; a conversational microphone track paid one
  whole window per utterance. Short regions separated by up to 10 seconds of silence are now packed
  into a single window. On a measured 39-minute recording the microphone track held 5.5 minutes of
  speech in 85 regions and took 14 minutes of wall time; it now builds about 12 regions instead.
  Hallucination cleanup is unchanged: the silence-phrase blocklist still checks the raw
  speech-detection spans, not the merged regions.
- Transcript search highlighting now matches case-insensitively with the same ordinal comparison the
  library-wide transcript search uses, so what the transcript view highlights is exactly what
  **Replace all** replaces.
- SRT and VTT exports skip a segment whose text an edit emptied, instead of writing a
  speaker-labelled blank cue; SRT cue numbering stays contiguous. The text and Markdown exports
  already dropped blank segments.

## [0.5.1-beta.1] - 2026-11-17

### Fixed

- Recording failed to start with **No channel conversion from 4 to 2 channels** on machines whose microphone or output device reports more than two capture channels (a four-channel laptop microphone array, or a surround endpoint captured through loopback). Such a source is now folded down to the stereo working format — using the device's speaker layout where it declares one (dropping the LFE), and averaging the channels where it does not. A device whose sample container still cannot be decoded now disables just that one source, with the reason recorded, instead of failing the whole recording.

## [0.5.0-beta.1] - 2026-11-11

### Added

- Transcript tab: a completed recording now has **Recording** and **Transcript** tabs (`Ctrl+T` opens the Transcript tab directly). The transcript fills the window with a centred reading column, colour-coded speaker labels, a right-hand panel for Speakers/Segments display mode, show-timestamps, font size, and speaker renaming, and a compact playback bar. Search matches and seeks scroll the matching paragraph or segment into view. Two new settings persist across restarts: transcript reading font size (12-24, default 15) and whether timestamps are shown on each paragraph/segment (default on). Finishing a fresh transcription now jumps straight to the Transcript tab.
- Silence-gated transcription: an optional, explicitly downloaded Silero VAD model (**Download silence detection model** / **Remove silence detection model** on the completed-recording transcription card, ~0.9 MB) detects speech regions before Whisper runs, so Whisper only transcribes audio the VAD actually heard speech in. When the model is not installed, transcription still runs, ungated, and the completion status says "silence skipping unavailable: silence detection model is not installed."
- Transcript cleanup: after Whisper, every track's segments pass through a pure post-filter that drops sub-100ms timestamp-token stubs, exact-duplicate echoes, runs of 3+ identical consecutive segments (repetition loops), and a small set of silence-hallucination phrases (`thank you`, `you`, etc.) — the last only where the VAD confirmed no speech, so a genuinely spoken "Thank you" is never removed on text alone.

### Changed

- Whisper now runs with `.WithNoContext()`, so one window's hallucinated text can no longer condition (and poison) the next window's decoding — the direct fix for the 148-repeat loops the owner observed on a real recording.

### Fixed

- ComboBoxes (model, language, sort order, speaker count, device/application pickers, Settings pane) showed the item's internal type/record text instead of its label in the closed selection box.
- The Tags box on the completed-recording card now shows the selected tag and accepts typed text; previously selecting a suggestion left it blank and typing was impossible.
- Cancelling a transcription while Whisper was running could crash the app (the native context was freed while inference was still in flight) and could record a bogus partial transcript instead of preserving the existing one; the processor is now disposed asynchronously after the native call has stopped.
- Requesting a fixed speaker count could silently return a single speaker because the global re-clustering let a fraction-of-a-second outlier occupy one of the requested slots; clustering is now mass-aware, and the status line says when fewer speakers than requested could be told apart.
- Speaker identification results were discarded when the transcript was finalized (every diarized id except the first was reset to the default speaker), so the diarized track always saved as a single speaker; ids are now preserved and named `Speaker N`.
- Typing a speaker name on a long transcript no longer freezes the app; the Speaker view's turn and segment labels update in place instead of rebuilding the whole view on every keystroke.

## [0.4.0-beta.1] - 2026-09-11

### Added

- Recording tags: free-form, multiple tags per recording, stored as `tags` in each recording's `recording.json`, shown as chips in the library sidebar and editable from the completed-recording card.
- Universal library search matching recording names or transcript text, with a per-row match count and timestamped snippet; opening a transcript-matched row carries the query into the transcript view's existing highlight/Prev/Next/seek behavior.
- Tag filter chips (any-of) under the library search box that narrow the recording list, combinable with the search query.

## [0.3.0-beta.1] - 2026-09-11

### Added

- Local, offline speaker identification (sherpa-onnx pyannote segmentation + 3D-Speaker embeddings/clustering) run after Whisper on the computer track and on imported audio; the microphone track is always the single speaker "You".
- Editable speaker names and a Speaker view that collapses consecutive same-speaker segments into readable paragraphs; per-segment speaker reassignment stays available in the Segments view.
- An explicit, cancellable, hash-verified speaker-model download/removal flow, matching the existing Whisper model manager pattern.
- Text/Markdown exports and copy commands now group by speaker turn; SRT/VTT cues and the Segments view show the speaker's name.
- `transcript.json` schema version 2 (adds `speakers` and per-segment `speakerId`); version-1 transcripts still load and receive default speaker assignments.

### Changed

- Speaker identification now diarizes in parallel across chunks (using the same thread-count setting as Whisper) instead of one single-threaded native pass, and a cancel returns control within roughly one chunk's processing time instead of waiting for the whole file.
- Added a "Speaker match sensitivity" setting (0.3-0.9) controlling the Auto-mode speaker-clustering threshold; the "Transcription threads" setting is relabeled to make clear it also controls speaker-identification parallelism.

## [0.2.0-beta.1] - 2026-09-10

### Added

- Native x64 WPF recording interface for Windows 10 build 19041 and later.
- Selectable microphone, system-loopback endpoint, and per-process-loopback capture.
- Wall-clock-paced, source-separated WAV recording plus mixed playback audio.
- Incremental storage, structured metadata and logs, persistent device settings, playback, and recording history.
- Explicit, cancellable Whisper model management under the per-user application-data directory.
- Local post-recording transcription with non-destructive preprocessing, source labels, timestamp merging, partial-result handling, and persisted transcript data.
- A transcript viewer wired into the completed-recording view: click-to-seek timestamps, in-place segment editing with save, search with next/previous navigation, copy (with or without timestamps), and export to Text, Markdown, SRT, VTT, or JSON.
- Recording rename and confirmed delete, wired into the completed-recording view.
- WAV, MP3, MP4, M4A, MOV, AAC, WMA, and FLAC import (**Import audio or video…**) that builds a 48 kHz stereo float playback recording; audio sources receive byte-identical managed copies while video containers are decoded in place without copying the video.
- Recording-library search by name, newest/oldest sorting, and a per-recording transcription-status label in the sidebar.
- Automatic crash recovery: a recording interrupted by a hard termination is repaired on the next launch (stale WAV headers fixed, `mix.wav` regenerated from the existing synchronized mixer), marked **Recovered** in the library, and reported with a one-line notice. Can be disabled in settings.
- A **Settings** screen (sidebar footer): default transcription model/language, automatic transcription after a recording finishes, default library sort order, default transcript export format, crash-recovery toggle, storage-folder shortcuts with **Open folder** buttons, a **Copy diagnostics** button, and an About section (version, OS, architecture, license status).
- Application icon (a microphone/waveform glyph), generated by a reproducible tool under `tools/`.
- Per-monitor-v2 DPI awareness so the UI stays crisp on mixed-DPI multi-monitor setups.
- Single-instance guard: a second launch surfaces the existing window and exits.
- Keyboard shortcuts: `Ctrl+R` record, `Ctrl+S` stop, `Ctrl+P` play/pause, `Ctrl+N` new recording, `Ctrl+I` import, `F1` settings.
- Window position and maximized state are remembered between runs, clamped so a disconnected monitor cannot strand the window offscreen.
- Accessibility names and tooltips on the primary controls.
- Self-contained x64 publish automation and a portable ZIP that does not require a separately installed .NET runtime.
- A per-user, no-elevation Inno Setup installer with Start Menu and optional desktop shortcuts; uninstall preserves all user data.
- GitHub Actions CI that enforces a warning-free Release x64 build, runs the test suite, and packages short-lived workflow artifacts for non-PR runs.
- Tag-triggered GitHub release automation that rebuilds and tests the tagged commit, then publishes checksummed portable and installer assets.
- Bundled Vulkan transcription acceleration with CPU fallback, configurable GPU device/thread options, and an optional verified CUDA 13 runtime-pack download.
- An expanded model manager with model sizes, installed state, recommendation badges, Large v3 Turbo, and curated Q5_0 variants.
- Authenticated in-app updates for the private repository, with DPAPI-protected credentials, SemVer prerelease ordering, SHA-256-verified installer assets, and off-by-default startup checks.

### Fixed

- Dropdown menus now use dark popup chrome and readable item foreground, selection, hover, and disabled states instead of the white-on-white WPF defaults.
- Manual release dry runs cannot publish even when dispatched against a tag reference; release creation now requires both a tag ref and a tag-push event.
- `AutomaticallyTranscribeAfterRecording` is now actually honored — it was previously a persisted setting that nothing read. It only runs after a recording finishes and only when a model is already installed.
- Deleting a recording no longer races an in-flight transcription of it; delete now waits for the transcription to actually stop, and the Delete button disables while a transcription is running.
- Selecting a different recording, or starting a new recording, while a rename/delete/import was in progress could clobber the selection or throw; both are now blocked until the in-progress action finishes.
- Switching to a different recording while it was being transcribed could silently save the finished transcript into the wrong recording's folder; the transcript is now saved to (and the UI only updated for) the recording it was actually generated for.
- A malformed `transcript.json` (e.g. hand-edited) could previously throw an uncaught exception during startup and permanently disable live level-meter/playback polling for the session; such files are now tolerated the same way a missing or corrupt transcript already was.
- Editing a transcript segment with only a trailing space or newline is now correctly flagged as an edit instead of being silently discarded from the "edited" indicator.
- If saving a renamed recording's metadata failed, the in-memory name is no longer left desynchronized from disk in a way that blocked retrying the rename.

### Known limitations of this beta

- Binaries and installers are unsigned, so Windows SmartScreen may warn.
- Real-world media import remains subject to the manual acceptance gate, including MP3 copy integrity and MP4 audio extraction on the target Windows codecs.
- Real hardware capture and long-duration synchronization remain unvalidated in the build environment.
- Model-download progress may remain indeterminate when the server response exposes no total length.
