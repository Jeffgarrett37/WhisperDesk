# Plan: 0.9.0-beta.1 feature batch (2026-12-09)

Owner-approved on 2026-12-09. Six features, built in five sequential stages, each stage ending
with a clean Release x64 build (zero warnings), all tests passing and its own commit. The release
is `0.9.0-beta.1` (version bump, `CHANGELOG.md`, owner-authorized tag). The manual gate stays
unrun; the owner will run the checks later. New manual rows are added to
`docs/manual-test-plan.md` and are NOT RUN.

Rejected by the owner (do not build): custom vocabulary / Whisper initial prompt, local
LLM summaries.

## Stage 1 - anonymous updates, tray recording, global hotkeys

- **Updates without a token.** The repo is public (2026-12-08). `GitHubUpdateService` must work
  with no token: send no `Authorization` header when none is saved, and use one if a token is
  saved (keeps working if the repo is ever made private again). SHA-256 verification is unchanged.
  Settings no longer says a token is required; the token field becomes optional and is described
  as such. Error text for 401/403/404 must not tell the user to save a token for a "private
  repository" unless a token was used; 403 with rate-limit headers says the hourly limit was hit.
- **Record from the tray.** The tray menu gains "Start recording" / "Stop recording" (text follows
  state, disabled when recording cannot start). Starting from the tray uses the current recorder
  settings exactly as the Record button does and does not open the window. The tray icon itself
  still never shows recording state (existing design).
- **Global hotkeys.** `Ctrl+Alt+R` toggles recording; `Ctrl+Alt+M` drops a marker (stage 2 wires
  the marker action; stage 1 registers the key and routes it to a command that is a no-op until
  stage 2). Registered with Win32 `RegisterHotKey` on the main window's `HwndSource` (the window
  handle exists even while hidden in the tray), behind an `IGlobalHotkeyService` so the
  ViewModel stays testable. Settings: both hotkeys can be changed or turned off; a key that
  another app already owns shows "unavailable" rather than failing silently. Persisted in
  settings.
- **Transcription conflict.** `CanRecord` still requires `!Transcription.IsBusy`. If the hotkey or
  tray asks to record while a manual transcription runs, the window is shown with the existing
  explanation. (Stage 4 changes this for queued work only.)

## Stage 2 - markers

- `RecordingMetadata.Markers`: list of `{ offsetMs, label? }`, serialized as `"markers"`, absent in
  old files (empty list). Kept in memory during a recording and written with the metadata at stop.
  The offset comes from the recording's elapsed time as the UI already shows it; nothing touches
  capture callbacks. Recovery after a crash loses unsaved markers; that is documented, not fixed.
- `Ctrl+Alt+M`, a "Marker" button on the live recording screen, and a tray menu item add a marker.
  Each adds a short confirmation in the live view (count of markers).
- Completed recording: markers appear on the waveform as ticks and in the Transcript tab as a
  compact list (time + editable label, delete); clicking one seeks playback. Text, Markdown, SRT
  and VTT exports are unchanged; JSON export and Markdown include markers.

## Stage 3 - compress recordings older than 14 days (FLAC)

- Settings: "Compress recordings older than N days" (on by default, N = 14). Lossless FLAC via
  the Windows Media Foundation FLAC encoder. FLAC holds integer PCM, so the float WAV is converted
  to 24-bit PCM (dithering not needed; the difference is below the noise floor of any real mic).
- What: each of `mic.wav`, `computer.wav`, `mix.wav` that exists in a completed recording older
  than N days (by `CreatedAt`). Imported originals (mp3, m4a and so on) are not touched.
- Safety: only when the app is idle (no recording, no transcription, the recording not open in
  the player); encode to `*.flac.part`, decode it back and check the frame count matches, rename
  to `.flac`, update `recording.json` (`Microphone.File`, `ComputerAudio.File`, `MixFile`) atomically, then
  delete the WAV. A failure leaves the WAV and the metadata untouched and is logged (no audio).
  Runs in the background at startup and every 6 hours, cancellable at shutdown.
- Every reader of these files must follow the metadata file name (playback, waveform,
  transcription preprocessing, speaker re-identification, recovery, delete). Recovery must never
  treat a compressed recording as interrupted. If the machine has no FLAC encoder, compression is
  skipped with one log line and a note in Settings.

## Stage 4 - batch transcription queue

- Library: multi-select, "Transcribe selected", and "Transcribe all untranscribed". Items queue
  and run one at a time using the default model/language from Settings and the existing pipeline
  (VAD, speakers, cleanup) unchanged. Each library row shows Queued / Transcribing / Done / Failed.
  The queue can be cancelled; cancelling keeps any existing transcript (existing rule).
- Recording wins over queued work: if recording is requested (button, tray or hotkey) while a
  queued item transcribes, that item is cancelled (its old transcript preserved), put back at the
  front of the queue, the queue pauses, recording starts, and the queue resumes after the recording
  is finalized. Whisper still never runs during capture.
- The queue is in memory only; it is not resumed after the app restarts.

## Stage 5 - remembered voices

- "Remember this voice" on a speaker in the transcript speaker list saves a voiceprint: the mean
  (unit-normalized) sherpa-onnx speaker embedding of that speaker's segments on the
  computer/imported track, with the speaker's current name. Stored in
  `%LOCALAPPDATA%\WhisperDesk\Voices\voices.json` (never committed, never logged; embeddings only,
  no audio). Remembering the same name again averages into the existing print.
- After diarization (transcription and re-identify), each cluster centroid is compared with the
  saved voices by cosine similarity; a match above a threshold names that speaker automatically
  (best match wins; a voice names at most one speaker per transcript). Names can still be edited.
- Settings → Voices: list of saved voices with rename and delete.
- The microphone speaker keeps its existing behaviour (`You`).
