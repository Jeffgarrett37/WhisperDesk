# WhisperDesk beta acceptance gate

Run this gate against one identified artifact and commit SHA. Every **[BLOCKING]** test must pass before a beta tag may be created. Store raw evidence under `artifacts/acceptance/`; commit only text and measurements under `docs/acceptance/`.

Before testing, build or install the x64 Release artifact, confirm endpoint names against Windows Settings, and start a record from `docs/acceptance/TEMPLATE.md`. For each recording, run the verifier against its folder and inspect UI warnings and Error/Fatal log entries. Default thresholds are 0.5 seconds and -60 dBFS.

## Recording and capture

### A — Microphone only [BLOCKING]

Preconditions: Connect a working USB microphone; set Computer Audio to **None**.

Steps: Select the microphone, record for 60 seconds while speaking intermittently, stop, and play the result.

Objective check: `.\scripts\verify-recording.ps1 -Path "<folder>"` exits 0; `mic.wav` and `mix.wav` measure 60 ± 0.5 s; `computer.wav` is absent; microphone peak exceeds -60 dBFS.

Subjective check: Speech is intelligible, with no system audio or audible dropouts.

Record: durations, mic peak/RMS, verifier exit, PASS/FAIL.

### B — All-system audio [BLOCKING]

Preconditions: Set Microphone to **None**; select **All system audio** and the current speakers/headphones; prepare YouTube or Spotify playback.

Steps: Play the source, record for 60 seconds, stop, and play the result.

Objective check: the verifier exits 0; `computer.wav` and `mix.wav` measure 60 ± 0.5 s; `mic.wav` is absent; computer peak exceeds -60 dBFS.

Subjective check: System audio is intelligible and contains no microphone input.

Record: durations, computer peak/RMS, endpoint, verifier exit, PASS/FAIL.

### C — Microphone plus all-system audio [BLOCKING]

Preconditions: Select a working microphone, **All system audio**, and its render endpoint.

Steps: Play audio, speak over it, record for 60 seconds, stop, and play the mix and both source tracks.

Objective check: the verifier exits 0; all three WAVs exist; both source peaks exceed -60 dBFS; source-duration spread is ≤ 0.5 s and mix duration agrees with the longer source within 0.5 s.

Subjective check: Both sources are audible in the mix and remain aligned.

Record: all durations/levels, spread, verifier exit, PASS/FAIL.

### D — Specific-process capture [BLOCKING]

Preconditions: Set Computer Audio to **Specific application**; select Chrome; prepare simultaneous Chrome and Spotify playback.

Steps: Play both sources and record. Open Chrome's task manager and confirm the audible tab belongs to the selected visible browser process tree. If audible renderer processes fall outside it, record the browser version and process tree.

Objective check: the verifier exits 0; `computer.wav` peak exceeds -60 dBFS; the meter responds to Chrome and returns to its noise floor when only Spotify plays. Record both readings.

Subjective check: Chrome is audible in playback and Spotify is not.

Record: browser/process details, active and Spotify-only readings, verifier exit, PASS/FAIL.

### E — Process silence preserves timeline [BLOCKING]

Preconditions: Select a specific application for computer capture.

Steps: Record 60 seconds: silence for 20 seconds, application audio for 10 seconds, then silence for 30 seconds.

Objective check: the verifier exits 0; `computer.wav` and `mix.wav` measure 60 ± 0.5 s, not 10 s; waveform/playback places sound at approximately 20–30 s.

Subjective check: Only the intended 10-second interval contains application sound.

Record: durations, audible start/end, peak, verifier exit, PASS/FAIL.

### F — Long synchronization [BLOCKING]

Preconditions: Select microphone plus system audio; arrange simultaneous count-in/clap cues near minutes 1, 15, and 29; note working-set memory.

Steps: Record for at least 30 minutes, create each cue, periodically record memory, then inspect all three cue points.

Objective check: the verifier exits 0; source-duration spread is ≤ 0.5 s; mix agrees with the longer source within 0.5 s; record start, maximum, and end working-set MiB and any sustained growth trend.

Subjective check: Each cue remains perceptually synchronized and no dropout is heard.

Record: durations/spread, cue offsets, memory measurements, verifier exit, PASS/FAIL.

### G — Captured application exits [BLOCKING]

Preconditions: Start specific-process capture, with microphone enabled for the two-source variant.

Steps: Produce application audio, close the selected application, continue at least 15 seconds, then stop.

Objective check: the verifier exits 0; earlier computer audio remains non-silent; the track spans the full recording; microphone duration is within 0.5 s when enabled; record metadata errors and matching Error/Fatal log entries.

Subjective check: WhisperDesk remains responsive and explains that the application exited and its remaining timeline is silent.

Record: durations/levels, UI message, metadata/log error, verifier exit, PASS/FAIL.

### H — Microphone disconnect [BLOCKING]

Preconditions: Start microphone plus healthy computer capture using a USB microphone.

Steps: Speak, disconnect the microphone, continue computer playback at least 15 seconds, then stop.

Objective check: the verifier exits 0; pre-disconnect microphone audio is preserved; computer peak exceeds -60 dBFS; source-duration spread is ≤ 0.5 s; record metadata errors and matching Error/Fatal entries.

Subjective check: WhisperDesk does not crash, computer audio continues, and the failure is reported.

Record: durations/levels, UI message, metadata/log error, verifier exit, PASS/FAIL.

## Safety and recovery

### S1 — Controls remain inert during capture [BLOCKING]

Preconditions: Start any two-source recording.

Steps: Try every source selector and history item while recording; stop normally.

Objective check: record each attempt and confirm its value/selection did not change; the verifier exits 0.

Subjective check: Disabled state is visually clear.

Record: control matrix, verifier exit, PASS/FAIL.

### S2 — Second start is rejected [BLOCKING]

Preconditions: Start a recording.

Steps: Attempt a second start through UI automation or command invocation, then stop the original.

Objective check: exactly one new recording folder exists; it contains one Completed session; the verifier exits 0.

Subjective check: The original session continues without interruption.

Record: folder count, state-machine response, verifier exit, PASS/FAIL.

### S3 — Render endpoint disconnect [BLOCKING]

Preconditions: Start all-system capture, preferably with a healthy microphone.

Steps: Play audio, unplug the selected render endpoint, continue at least 15 seconds, then stop.

Objective check: the verifier exits 0; prior computer audio is non-silent; microphone continues when enabled; spread is ≤ 0.5 s; record metadata errors and matching Error/Fatal entries.

Subjective check: WhisperDesk remains responsive and reports the endpoint failure.

Record: durations/levels, UI message, metadata/log error, verifier exit, PASS/FAIL.

### S4 — Kill-mid-recording recovery [BLOCKING]

Preconditions: Enable **Recover interrupted recordings on startup** and start microphone plus computer capture.

Steps: After 30 seconds terminate WhisperDesk without Stop. Confirm source files grew. Relaunch, inspect the notice/chip, and play the result. Separately relaunch with recovery disabled against an interrupted folder and confirm it stays untouched.

Objective check: recovered metadata has `state: "Completed"`, `recovered: true`, and a recovery note in `errors`; `mix.wav` exists; the verifier exits 0 and measures approximately the pre-kill duration. For the disabled case, file sizes/timestamps are identical before and after.

Subjective check: playback works and the UI reports “Recovered 1 interrupted recording” with a **Recovered** chip.

Record: pre/post sizes, recovered duration/levels, note, verifier exit, disabled-case comparison, PASS/FAIL.

### S5 — Remembered microphone becomes unavailable [BLOCKING]

Preconditions: Persist a USB microphone selection, close WhisperDesk, then remove it.

Steps: Restart and inspect microphone selection.

Objective check: record the saved ID/name and displayed unavailable entry; confirm no available device ID was substituted.

Subjective check: The unavailable state prevents an accidental wrong-device recording.

Record: saved/displayed IDs and names, PASS/FAIL.

### S6 — Capture device wider than stereo [BLOCKING]

Preconditions: A microphone or output endpoint whose Windows format reports more than two channels (a four-channel laptop microphone array, or a surround render endpoint). Confirm the channel count in **Windows Settings -> System -> Sound** before starting.

Steps: Select that device, record about 30 seconds of speech, and stop.

Objective check: recording starts with no channel-conversion error; the newest log records the fold-down line and the device's capture channel count; `.\scripts\verify-recording.ps1` reports the expected duration and a non-silent enabled source; the source WAV is 48 kHz stereo float.

Subjective check: Speech is intelligible, at a sane level, and not obviously phase-cancelled or one-sided.

Record: device name and reported channel count, logged capture format, verifier numbers, PASS/FAIL.

### S7 — Switch headsets mid-recording, old one still connected [BLOCKING]

Status: **NOT RUN** (written 2026-12-04 with the device-switching work; no hardware test has been performed).

Preconditions: Two audio devices that stay connected for the whole test (for example the laptop's built-in microphone and a USB or Bluetooth headset), with **All system audio** selected for computer audio on the first device's speakers. If the headset has both a microphone and speakers, use it as the second device.

Steps: Start recording on the first device and speak for about 20 seconds with some system sound playing. Without stopping, press **Switch…** under the microphone meter, choose the headset's microphone, leave **Also switch computer audio to …** checked, and apply. Speak and play sound for another 20 seconds. Switch the microphone back to the first device (clear the pairing check box this time) and record 20 more seconds, then stop.

Objective check: no "stopped unexpectedly" line appears in the log or in the recording's issues; each switch logs `switched to … at …s; capture format …; reason user`; `recording.json` has three `deviceChanges` entries with `reason` `user` and increasing `offsetMs`, while `microphone.deviceId` still names the device the recording started with; `mic.wav`, `computer.wav` and `mix.wav` are one file each, about 60 s, 48 kHz stereo float, with the `.\scripts\verify-recording.ps1` verifier exiting 0; the audio from all three stretches is present in `mic.wav` and there is no more than a brief silent gap at each switch.

Subjective check: Switching feels instant and safe, nothing needed to be restarted, and the speech on either side of each switch is aligned with the system audio in `mix.wav`.

Record: devices used, the three `deviceChanges` offsets, the gap length at each switch (from the waveform), verifier numbers, PASS/FAIL.

### S8 — Unplug a device and pick a new one [BLOCKING]

Status: **NOT RUN** (written 2026-12-04; no hardware test has been performed).

Preconditions: A removable microphone (USB or Bluetooth headset) as the recording microphone and a second microphone that stays connected.

Steps: Start recording, speak for 15 seconds, then unplug (or power off) the recording microphone. Watch the window and the taskbar. Without replugging, open the picker (it should already be open), choose the second microphone, and apply. Speak for 15 more seconds and stop.

Objective check: within about a second of the unplug the taskbar button flashes once and a warning banner names the microphone as disconnected with the picker open under its meter; the log records the disconnect at Warning (not Error); the meter and status show the track stopped; after the pick the banner clears, capture continues, and `recording.json` has a `disconnect` entry followed by a `user` entry; the recording finalizes with `mic.wav` about 30 s and a silent stretch between the unplug and the pick.

Subjective check: The warning is impossible to miss without being alarming, and recovering needed only the picker.

Record: time from unplug to banner, log level of the disconnect line, the two `deviceChanges` entries, verifier numbers, PASS/FAIL.

### S9 — Unplug and replug the same device [BLOCKING]

Status: **NOT RUN** (written 2026-12-04; no hardware test has been performed).

Preconditions: A removable microphone as the recording microphone; computer audio on **All system audio** using its speakers if it has them (so both tracks are exercised).

Steps: Start recording and speak. Unplug the device, wait about 10 seconds without touching the window, replug it, and wait for the banner to clear on its own. Speak for 15 more seconds and stop.

Objective check: after the replug and within a few seconds (Windows must re-enumerate the endpoint, then the 2 s probe finds it) capture resumes on the same endpoint without any click; the log shows the disconnect at Warning and then `switched to … reason reconnect`; `recording.json` has a `disconnect` then a `reconnect` entry; the track holds silence for the unplugged interval and speech after it; the verifier exits 0. Repeat once, but pick a different microphone while the first is unplugged and then replug the first: it must **not** take capture back.

Subjective check: The recovery needs no attention from the user.

Record: unplug-to-resume time, both `deviceChanges` sequences, whether the second run stayed on the picked device, PASS/FAIL.

### S10 — Leave every source dead for five minutes [BLOCKING]

Status: **NOT RUN** (written 2026-12-04; no hardware test has been performed).

Preconditions: A removable microphone as the only enabled source (computer audio **None**), so unplugging it leaves no live source.

Steps: Start recording, speak for 10 seconds, unplug the microphone and do nothing. Watch the banner for the countdown. Once, in a second run, replug the device (or pick another) with about a minute left and confirm the countdown disappears.

Objective check: the banner shows "Recording stops in m:ss unless a device is selected" counting down from about 5:00; at zero the recording stops by itself through the normal path: `mix.wav` is built, the recording opens in the library, and `recording.json` has the issue `Stopped automatically: no audio source for 5 minutes.`; the duration is about 5 minutes after the unplug, not unbounded; in the second run the countdown disappears the moment a source is live again and recording continues past the original deadline.

Subjective check: The countdown is clear, and the automatically stopped recording is easy to find and open afterwards.

Record: banner wording, stop time relative to the unplug, the metadata issue text, second-run result, PASS/FAIL.

### S11 — A missing microphone falls back to the Windows default [BLOCKING]

Status: **NOT RUN** (written 2026-12-09; no hardware test has been performed).

Preconditions: A removable microphone (e.g. a Bluetooth headset) selected and saved, plus another microphone that Windows has set as its default input.

Steps: Quit WhisperDesk, disconnect the headset, start WhisperDesk. Reconnect the headset and press refresh devices. Open a completed recording. Then disconnect every microphone, restart, reconnect one and restart again.

Objective check: at start the Windows default microphone is selected and the Record screen shows "{headset} is unavailable. Using {default}." with a working × button; the notice never shows on a completed recording's page; after the headset returns the selection stays on the default (by design); with no microphone at all the selection is None for that run only, and the next run with a microphone connected picks it up rather than staying on None.

Record: devices, notice text, selection after each step, PASS/FAIL.

## Transcription acceleration

### X1 — Automatic GPU backend selection [BLOCKING]

Preconditions: Use the target GPU machine with its Vulkan driver present, no CUDA Toolkit, and
**Compute backend = Auto**. Install a model suitable for a short real recording.

Steps: Restart WhisperDesk, transcribe the recording, and inspect the acceleration status and
filtered backend/device log lines.

Objective check: the packaged runtime reports `LoadedLibrary = Vulkan`; inference completes; the
selected device/backend is recorded; no Whisper factory or inference activity occurs during any
recording interval; no transcript text appears in logs.

Subjective check: The UI reports the actual fallback plainly and the transcript is usable.

Record: backend, device description/index, model, elapsed inference time, filtered log result,
PASS/FAIL.

### X2 — Forced CPU fallback [BLOCKING]

Preconditions: Use the same recording/model; select **CPU** and restart WhisperDesk.

Steps: Transcribe and inspect status/log output.

Objective check: `LoadedLibrary = Cpu`; inference completes without loading Vulkan/CUDA; configured
thread count is recorded (`0` must resolve to the documented auto value).

Subjective check: The UI identifies CPU and remains responsive.

Record: loaded library, configured/resolved threads, elapsed inference time, PASS/FAIL.

### X3 — CUDA pack download, verification, and removal [BLOCKING]

Preconditions: Ensure no CUDA pack or `.part` content exists. This row may be performed without the
CUDA Toolkit; actual CUDA inference additionally requires Toolkit 13.0.1+.

Steps: Download the pack in Settings, inspect the installed file set, restart and inspect the
missing-toolkit/fallback message when applicable, then remove the pack and inspect the directory.

Objective check: the nupkg hash matches the pinned value; exactly the five allowlisted
`runtimes\cuda\win-x64\*.dll` files are installed after an atomic move; no `.part` remains; removal
deletes the pack. Without the toolkit, Vulkan/CPU fallback is explicit rather than reported as CUDA.

Subjective check: Progress, prerequisite, restart, and removal messages are understandable.

Record: downloaded bytes/hash, installed filenames, toolkit state, loaded fallback, post-remove
inventory, PASS/FAIL.

### X4 — Vulkan device-index switch [BLOCKING]

Preconditions: Use the reference dual-adapter machine (RTX 4060 Laptop plus Intel Iris Xe), Vulkan
backend, and one installed model.

Steps: Transcribe once with each valid device index, restarting after each setting change.

Objective check: both runs complete; filtered native output identifies the intended adapter for
each index; record elapsed time and any invalid-index behavior.

Subjective check: Device selection is understandable and a bad index fails safely.

Record: index-to-adapter mapping, runtime, elapsed times, PASS/FAIL.

## Models and transcription

### M1 — Model download lifecycle [BLOCKING]

Preconditions: Ensure `small.en` is not installed and inventory the Models folder.

Steps: Start download and observe progress. Cancel mid-flight and inspect the folder. Download again, use it for a short transcription, then delete it in the UI.

Objective check: cancellation leaves no `.part` or truncated final model; success leaves one atomically named model with recorded size; deletion removes it. Record numeric versus indeterminate progress—indeterminate is informational if no content length is exposed.

Subjective check: Download, cancellation, retry, and deletion states are understandable.

Record: progress mode, names/sizes, `.part` counts, usability, PASS/FAIL.

### M2 — Turbo and quantized model downloads [BLOCKING]

Preconditions: Ensure Large v3 Turbo and at least one Q5_0 catalog entry are not installed.

Steps: Download Large v3 Turbo and one curated quantized model from the Settings model manager;
transcribe a short real recording with each; then remove both.

Objective check: final filenames and sizes match the selected catalog rows; no `.part` remains;
both models load and complete inference on the selected backend; removal deletes each final file.

Subjective check: Size, installed state, recommendation badge, and per-row actions remain clear.

Record: model keys/files/sizes, backend/device, inference result/time, post-remove inventory,
PASS/FAIL.

### M3 — Speaker model download, hash verification, and removal [BLOCKING]

Preconditions: Ensure the speaker models are not installed.

Steps: Select **Download speaker models**; observe progress. After completion, select **Remove speaker models**. Repeat the download once more.

Objective check: both `pyannote-segmentation-3.0.onnx` and `3dspeaker-eres2net-base-16k.onnx` exist under `%LOCALAPPDATA%\WhisperDesk\Models\speaker\` with the documented byte sizes and SHA-256 hashes (see [transcription.md](transcription.md#speaker-identification)); no `.part` file remains after success; removal deletes both final files; a repeated download succeeds cleanly.

Subjective check: the state label and buttons clearly reflect installed/not-installed at every step.

Record: filenames/sizes/hashes, `.part` absence, removal result, PASS/FAIL.

### M4 — Silence-detection model download, hash verification, and removal [BLOCKING]

Preconditions: Ensure the silence-detection (VAD) model is not installed.

Steps: On the completed-recording transcription card, select **Download silence detection model**; observe progress. After completion, select **Remove silence detection model**. Repeat the download once more. Separately, start a download and cancel it mid-flight.

Objective check: `ggml-silero-v5.1.2.bin` exists at `%LOCALAPPDATA%\WhisperDesk\Models\vad\ggml-silero-v5.1.2.bin` with size 885,098 bytes and the documented SHA-256 (see [transcription.md](transcription.md#silence-detection-and-cleanup)); no `.part` file remains after success; removal deletes the final file; a repeated download succeeds cleanly; cancelling mid-download leaves no `.part` file behind.

Subjective check: the state label and buttons clearly reflect installed/not-installed at every step, and cancellation is understandable.

Record: filename/size/hash, `.part` absence (including after cancel), removal result, PASS/FAIL.

### T5 — Speaker identification on a real two-person import [BLOCKING]

Preconditions: Install a Whisper model and the speaker models; obtain a real imported recording with at least two distinct speakers.

Steps: Enable **Identify speakers**, leave speaker count on Auto, and transcribe. Rename one detected speaker by typing the new name character by character, save, close, and reopen the recording. Export Text, Markdown, and SRT and inspect each. Switch to the Segments view and back to Speakers.

Objective check: at least 2 speakers are detected; the renamed speaker's new name appears in the reloaded transcript, in every export, and in both views; the Speaker view shows consecutive same-speaker segments collapsed into paragraphs; on a transcript of at least 30 minutes, the UI stays responsive while typing the new name (no beachball/ghosting, each keystroke shows immediately).

Subjective check: speaker boundaries are plausible against the audio; the renamed label reads naturally throughout.

Record: speaker count found, diarization wall-clock time, rename persistence, export excerpts (names only, no transcript text), PASS/FAIL.

### T6 — Mic + computer recording keeps `You` and clusters the computer track [BLOCKING]

Preconditions: Install a Whisper model and the speaker models; make a real microphone-plus-computer recording with at least two people audible on the computer track.

Steps: Enable **Identify speakers** and transcribe.

Objective check: every microphone-track segment is attributed to `You`; only the computer track is diarized into `computer-N` speakers; the microphone track is not sent through diarization (no diarization log entry for the `You` source).

Subjective check: the mic/computer split reads correctly in the Speaker view.

Record: speaker ids/names produced, confirmation the mic track was skipped, PASS/FAIL.

### T7 — v1 transcript from a pre-0.3 build still loads and gains default speakers [BLOCKING]

Preconditions: A `transcript.json` with `"schemaVersion": 1` and no `speakers`/`speakerId` fields (from before this checkpoint, or hand-authored to match that shape).

Steps: Open the recording in this build. Switch to the Speaker view. Save the transcript (e.g. after a trivial edit) and re-open.

Objective check: the transcript loads without error; segments show default speaker names (`You`/`Speaker 1`/etc.) matching their original source; after the save, `transcript.json` reports `"schemaVersion": 2` with a populated `speakers` array.

Subjective check: nothing about the transcript's original text or timing appears to have changed.

Record: before/after schema version, default speaker names assigned, PASS/FAIL.

### T8 — Cancel during speaker identification returns within seconds [BLOCKING]

Preconditions: Install a Whisper model and the speaker models; obtain a real recording (at least several minutes) with at least two distinct speakers so speaker identification runs for a noticeable amount of time.

Steps: Enable **Identify speakers** and transcribe. Watch the status message until it reads "Identifying speakers…", then select **Cancel**. Note the wall-clock time from clicking Cancel until the UI reports the transcription as canceled. Inspect the day's log file for a Warning about an abandoned in-flight chunk finishing in the background.

Objective check: the UI returns control (progress stops, Cancel is no longer needed) within a few seconds of clicking it — not the minutes it took before checkpoint 8b — and the status message reads "Transcription canceled. Speaker identification is finishing its current chunk in the background; its result is discarded." The log shows the diarizer's start/finish Information lines (duration, chunk count, worker count, mode) for any diarization that did complete, and a Warning line if a chunk was abandoned.

Subjective check: the app does not appear frozen or unresponsive at any point during or after the cancel.

Record: time from Cancel click to UI reporting canceled, status message text, presence/absence of the abandoned-chunk warning log line, PASS/FAIL.

### T9 — Transcript tab reading view [BLOCKING]

Preconditions: Open a recording that already has a saved transcript with at least two speakers.

Steps: Open the recording (it should open straight onto the Transcript tab) and maximise the window. Toggle between the Speakers and Segments display modes in the right-hand panel. Toggle "Show timestamps" off and on. Increase and decrease the font size a few steps, then restart WhisperDesk and reopen the recording to confirm the font size persisted. Rename a speaker by typing the new name character by character and confirm the coloured label updates in place without the window freezing. Type a search term that matches text later in the transcript and confirm Prev/Next scroll the highlighted match into view. Click a paragraph or segment timestamp and confirm playback seeks to it. Edit a segment's text in the Segments view and select **Save edits**. Finally, switch to the Recording tab and press `Ctrl+T` to confirm it returns to the Transcript tab.

Objective check: the transcript pane fills the window with a centred reading column (not the old ~380px box); the display-mode toggle, timestamp visibility, and font size all update immediately and the font size survives a restart; the renamed speaker's coloured label updates everywhere it appears without a rebuild freeze; the search match scrolls into view via Prev/Next; the clicked timestamp seeks playback; the edited segment's text is persisted after Save; `Ctrl+T` opens the Transcript tab from the Recording tab.

Subjective check: the reading column is comfortably wide and centred at full-screen width, speaker colours make the transcript easy to scan, and none of the above interactions feel sluggish or unresponsive.

Record: font size before/after restart, rename responsiveness, search/seek behavior, save confirmation, PASS/FAIL.

### T10 — Silence gating and repetition cleanup [BLOCKING]

Preconditions: Install the silence-detection model.

Steps: Record at least 60 seconds with at least 20 seconds of silence at the start, then speak, saying "Thank you" once partway through. Transcribe. Inspect the day's log file for the speech-detection and cleanup lines. Separately, import a roughly 2-minute silent WAV file and transcribe it. Finally, remove the silence-detection model and re-transcribe the first recording.

Objective check: with the model installed, no segments fall within the silent lead-in; the spoken "Thank you" is present in the transcript; no run of identical consecutive segments appears anywhere in the transcript; the log shows an Information line matching "Speech detection ... region(s)" and a "Transcript cleanup ..." line, both with numeric counts only, never transcript text. The imported ~2-minute silent WAV produces a `Complete` transcript with zero segments. After removing the model, the completion status line ends with "silence skipping unavailable: silence detection model is not installed."

Subjective check: the kept "Thank you" reads naturally in context and the transcript no longer shows the repeated/silence-hallucination artefacts described in [transcription.md](transcription.md#silence-detection-and-cleanup).

Record: segment count before/after the silent lead-in, confirmation "Thank you" was kept, longest run of identical consecutive segments, log line text (counts only), silent-import segment count, post-removal status line text, PASS/FAIL.

### T11 — Transcript editing and find/replace [BLOCKING]

Preconditions: Open a recording that already has a saved transcript with at least two speakers, on the Transcript tab.

Steps: In the **Speakers** view, click into a paragraph, correct a misspelled word, and click elsewhere so the paragraph loses focus. Switch to the **Segments** view and confirm the correction landed on the segment that held the word and that the other segments are unchanged. Switch back, click a timestamp near the edit, and confirm playback still seeks to the right place. Now type a word that occurs several times into the search box, type a replacement, and select **Replace** once, then **Replace all**. Clear the replacement box, search for a name or number you want removed, and select **Replace all** with the replacement empty. Select **Save edits**, switch to another recording and back, then close and reopen WhisperDesk. Finally export SRT and inspect it, and open the recording's `transcript.json`.

Objective check: the paragraph edit is confined to the segment that held the changed words; timestamps and speaker labels are unchanged by every edit; **Replace** changes one match and **Replace all** changes the rest, case-insensitively; an empty replacement removes the matched text; after **Save edits** every change survives both a recording switch and an application restart; `transcript.json` shows the edited `text` while each segment's `originalText` still holds Whisper's wording; the SRT export reflects the edits, has contiguous cue numbers, and contains no blank speaker-labelled cue.

Subjective check: editing a paragraph in the reading view feels like editing a document rather than fighting a grid, and the Replace controls are discoverable next to the search box.

Record: the kind of edit made (not the transcript text itself), replace counts reported in the status line, confirmation of persistence across restart, SRT cue numbering, PASS/FAIL.

### T12 — Transcript follows playback [BLOCKING]

Status: **NOT RUN.** Written 2026-12-05 alongside the feature; nobody has seen it on screen.

Preconditions: Open a recording of a few minutes that has a saved transcript with at least two speakers, on the Transcript tab, with the window large enough that the transcript needs scrolling. Run it from a build you can leave running; to capture a trace for step 5, start WhisperDesk with the environment variable `WHISPERDESK_LOG_LEVEL=Debug` (Serilog then also writes Debug lines, which for this feature are scroll offsets only, never transcript text).

Steps:
1. Press **Play** with the **Speakers** view showing. Watch the paragraph being spoken, then let it play across several paragraph changes. Repeat in the **Segments** view.
2. While it plays, scroll away by mouse wheel, then by dragging the scrollbar, then by PageDown, one at a time. Each time, note whether the list stays where you put it, keeps scrolling without jumping back to the top or to another place, and whether a **Back to playing** button appears over the bottom of the reading area while the highlight keeps moving off-screen.
3. Click **Back to playing**. Then scroll away again and instead click a timestamp.
4. Press **Pause**, scroll around, then **Stop**. Then press **Play** again.
5. With a recording that has no transcript yet, start **Transcribe**, and while it runs go to the Recording tab and press **Play**. When transcription finishes (it jumps to the Transcript tab), watch the highlight.
6. If the list ever jumps while you scroll during playback, note the time and open today's log in `%LOCALAPPDATA%\WhisperDesk\Logs`: the `Transcript list ... scrolled ... px` Debug lines show the size of each jump, whether the app itself scrolled (`programmatic True`), and whether playback was active.

Objective check: the paragraph (Speakers) or segment (Segments) containing the playback position has a calm teal highlight that moves as the audio moves, distinct from the violet selected row and the amber search-match tint, in both the Light and Dark themes; while following, the playing row is kept in view without jumping when it is already visible; any manual scroll (wheel, scrollbar, PageUp/PageDown) stops the following and shows **Back to playing**, and the list never snaps back to the top or elsewhere on its own while you scroll during playback; **Back to playing** brings the playing row into view and following continues; clicking a timestamp also resumes following; pausing or stopping leaves the highlight on the last row and does not scroll; **Play** is available and works while a transcription is running, and a transcript that finishes mid-playback keeps highlighting the right row; **Stop** does not move the highlight to the first row.

Subjective check: following feels steady (no twitching on short rows, no sudden large jumps), and the Back to playing button is easy to notice without covering the text you are reading.

Record: which input stopped following (wheel, scrollbar, key), whether any jump was seen and at what moment, the Debug trace lines for any jump, theme(s) checked, whether play during transcription worked, PASS/FAIL.

### T13 — The recording's model list shows only downloaded models [BLOCKING]

Status: **NOT RUN** (written 2026-12-09).

Preconditions: Two models downloaded; the Settings default set to a model that is **not** downloaded.

Steps: Open a recording and open its Model dropdown; transcribe. Download a third model from Settings and return; delete one from Settings and return. Then delete every model and open a recording.

Objective check: the dropdown lists only downloaded models and starts on a downloaded one (the default if downloaded, else the first); Settings still shows the undownloaded default; the list follows downloads and deletions; with no model downloaded the dropdown is replaced by a **Download a model** link that opens Settings → Models.

Record: dropdown contents at each step, PASS/FAIL.

### T1 — Native inference and source merge [BLOCKING]

Preconditions: Install `small.en`; choose a real microphone-plus-computer recording with overlapping speech.

Steps: Transcribe, inspect labels/timestamps/overlap ordering, and seek from sample segments. Start another recording with the model installed and attempt transcription actions during capture.

Objective check: segments include both `You` and `Computer`; timestamps are monotonic per source and seek within 1 second of speech; overlaps remain overlaps; logs show no model-load/inference event between recording start and stop.

Subjective check: Text is plausible and overlapping speakers remain attributable.

Record: counts by source, sampled seek offsets, overlap example, log interval, PASS/FAIL.

### T2 — Cancel during real inference [BLOCKING]

Preconditions: Save a completed transcript, then begin a new inference run on that recording.

Steps: Cancel while native inference is active; close and reopen the recording.

Objective check: SHA256/size of `transcript.json` before and after cancellation match; the stored transcript remains parseable.

Subjective check: UI returns to a usable state without presenting partial output as complete.

Record: before/after size/SHA, cancellation state, PASS/FAIL.

### T3 — Transcript round-trip and exports [BLOCKING]

Preconditions: Open a completed transcript.

Steps: Edit a segment, save, close/reopen, and inspect `transcript.json`. Export Text, Markdown, SRT, VTT, and JSON and open each.

Objective check: edited `text` persists while `originalText` retains its generated value; five non-empty exports exist; SRT/VTT timestamps and JSON parse.

Subjective check: Each export is readable and reflects the edit.

Record: values without committing transcript text, export names/sizes, PASS/FAIL.

### T4 — Auto-transcribe only after finalization [BLOCKING]

Preconditions: Install a model and enable auto-transcription.

Steps: Record and stop; observe files/logs. Repeat after removing the model.

Objective check: with a model, metadata is Completed and `mix.wav` finalized before inference starts; without a model, no inference starts and no partial transcript appears.

Subjective check: UI clearly transitions from finalization to transcription.

Record: stop/finalization/inference timestamps, no-model behavior, PASS/FAIL.

### I1 — Real MP3 and MP4 import [BLOCKING]

Preconditions: Obtain a real known-good MP3 and an MP4 with audible speech; record original sizes and durations.

Steps: Import and play both recordings, then transcribe both if a model is installed. Inspect each recording directory after the imports.

Objective check: MP3 metadata references a byte-identical managed `import.mp3`; MP4 metadata has no managed-file reference and no video copy exists in the recording directory; each `mix.wav` is 48 kHz stereo float; the verifier exits 0; mix duration is within 0.5 s of its source and peak exceeds -60 dBFS.

Subjective check: Playback and any transcripts are intelligible without obvious decode artifacts.

Record: source/managed SHA and sizes, absence of an MP4 copy, durations/levels, verifier exits, PASS/FAIL.

## Desktop behavior and packaging

### U1 — Update token storage and diagnostics exclusion [BLOCKING]

Preconditions: Create a fine-grained GitHub token with read access only to this private repository;
capture the current `settings.json` and diagnostics output without recording their full contents.

Steps: Save the token, restart WhisperDesk, perform a check, use **Copy diagnostics**, inspect
`settings.json`, clear the token, and try checking again.

Objective check: `update-token.bin` exists while saved and is not plaintext; neither the token nor
a token field appears in settings, diagnostics, or logs; after Clear the file is absent and checks
require a token.

Subjective check: Save/clear/access-failure states are understandable and the PasswordBox never
reveals the stored value.

Record: token-file presence/size only, exclusion checks, clear result, PASS/FAIL. Never record the
token itself.

### U2 — End-to-end authenticated update [BLOCKING]

Preconditions: Install an older signed-or-identified test build, preserve representative
Recordings/Models/settings/logs, and publish a newer private prerelease with its installer and
`SHA256SUMS.txt`. Enable **Include prerelease updates**.

Steps: Check for updates, select **Download and install**, observe download/hash verification and
application shutdown, allow the silent installer to complete, relaunch, and inventory user data.

Objective check: the newest SemVer release is selected from `/releases`; both assets are fetched
through the authenticated asset API; staged Setup SHA-256 matches the manifest; the old process
exits; the installed ProductVersion is newer; all `%LOCALAPPDATA%\WhisperDesk` data counts/sizes
match the pre-update inventory.

Subjective check: Status/progress are clear and relaunch opens the updated app normally.

Record: old/new versions, release tag, asset names/hash, process/installer timing, before/after
data inventory, PASS/FAIL.

### D1 — Single-instance guard across reboot [BLOCKING]

Preconditions: Reboot and ensure no WhisperDesk process runs.

Steps: Launch WhisperDesk, then launch the same artifact again.

Objective check: process count remains one; second process exits within 5 seconds; first stays responsive.

Subjective check: No duplicate window remains.

Record: process IDs/count, second exit time/code, PASS/FAIL.

### D2 — Window placement after monitor disconnect [BLOCKING]

Preconditions: Place WhisperDesk on a secondary monitor and close it.

Steps: Disconnect that monitor, reboot, and relaunch.

Objective check: main-window bounds intersect the remaining virtual screen and the full title bar is reachable.

Subjective check: The window is usable without reconnecting the monitor.

Record: saved/restored/virtual-screen bounds, PASS/FAIL.

### D3 — Close hides to the tray and recording continues [BLOCKING]

Status: NOT RUN.

Preconditions: Real hardware; a microphone (and optionally computer audio) selected; Windows' microphone-in-use indicator visible.

Steps: Start a recording. Close the window with the title-bar X (repeat once with Alt+F4 and once with the taskbar "Close window"). Wait several minutes. Reopen from the tray icon, stop the recording, and play it back.

Objective check: no balloon, toast, flash or sound appeared when the window hid; the process kept running and the window left the taskbar; the recording duration matches wall-clock time and `mic.wav`/`computer.wav` have audio across the hidden period; with no recording running, closing the window leaves the microphone-in-use indicator off (idle meters stopped) and it comes back when the window is reopened.

Subjective check: Closing feels like "go to the tray", never like quitting.

Record: hidden duration, recording duration, any notification seen, mic-in-use indicator behaviour, PASS/FAIL.

### D4 — Tray icon and menu [BLOCKING]

Status: NOT RUN.

Preconditions: Real Windows 11 desktop; try a light and a dark taskbar and 100 % and 150 % scaling.

Steps: Look at the notification area and the `^` overflow flyout. Left-click and double-click the icon. Right-click it. Hide the window, then launch WhisperDesk again from Start. Start a recording, hide the window, and choose **Quit WhisperDesk**.

Objective check: the icon is the microphone glyph on every taskbar colour and never changes to a recording dot; it sits in the overflow unless the user promotes it; **Open WhisperDesk**, left-click and double-click restore the window; relaunching from Start restores a hidden window and the second process exits; **Quit** mid-recording stops and finalises the recording with no confirmation dialog and the icon leaves the tray without a ghost.

Subjective check: The glyph is readable and crisp at both scales.

Record: taskbar mode and scale, icon location, restore paths tried, finalised recording duration, PASS/FAIL.

### D5 — Sign-out and installer with the app in the tray [BLOCKING]

Status: NOT RUN.

Preconditions: A WhisperDesk build installed per-user; a newer installer available.

Steps: (a) Start a recording, hide the window, and sign out of Windows; sign back in and launch WhisperDesk. (b) With the window hidden, run the newer Setup.

Objective check: (a) the recording is finalised or recovered with its audio intact and no stuck process remains; (b) Setup asks the user to close WhisperDesk (the installer's `AppMutex`), **Quit** from the tray lets it continue, and the upgrade completes and launches.

Subjective check: The prompts make sense with no visible window.

Record: recording outcome after sign-out, Setup prompt text, upgrade result, PASS/FAIL.

### P1 — Installer lifecycle and user-data survival [BLOCKING]

Preconditions: Use a supported clean x64 Windows account; identify installer filename/SHA; take a baseline evidence snapshot.

Steps: Run `WhisperDesk-Setup-<version>.exe`; launch from Start; make one hardware recording, download a model, and transcribe; collect evidence; uninstall through Windows Settings; inspect `%LOCALAPPDATA%\WhisperDesk`.

Objective check: no elevation prompt; installed ProductVersion is recorded; recording verifier exits 0; after uninstall, Recordings, Models, Logs, settings, and transcripts remain with matching counts/sizes.

Subjective check: Start Menu launch and uninstall complete normally.

Record: artifact SHA, ProductVersion, before/after counts/sizes, verifier exit, PASS/FAIL.

### P2 — Portable launch without Desktop Runtime [BLOCKING]

Preconditions: Use a supported clean x64 machine. Run the evidence collector and verify—not assume—that the .NET Desktop Runtime is absent. Identify portable ZIP filename/SHA.

Steps: Extract `WhisperDesk-<version>-win-x64-portable.zip` completely and run `WhisperDesk.App.exe`.

Objective check: evidence reports no Microsoft.WindowsDesktop.App runtime; process stays up at least 30 seconds with one main window; Settings opens; record ProductVersion and Error/Fatal count.

Subjective check: Main window and Settings render/respond normally.

Record: runtime evidence, artifact SHA, ProductVersion, process/window observation, error count, PASS/FAIL.

## Library organization

### L1 — Tag round-trip persists across restart, rename, and delete [BLOCKING]

Preconditions: Open a completed recording; note whether its `recording.json` currently has a `tags` field.

Steps: Add two tags to the recording from the completed-recording card, then remove one. Restart WhisperDesk. Rename the recording. Then delete a different, separately tagged recording.

Objective check: after adding, `recording.json` gains a `"tags"` array containing the normalized added values; after removing one, the array reflects only the remainder; after restart, the same tag chips reappear unchanged in both the library row and the completed-recording card; after the rename, `tags` is unchanged; after the delete, the deleted recording's folder (and its tags) is gone and no other recording's tags are affected.

Subjective check: adding and removing a tag feels immediate, and the chips read naturally in the sidebar row and on the card.

Record: `recording.json` `tags` values before/after add and remove, chip contents after restart, `tags` after rename, confirmation the deleted recording's tags are gone with it, PASS/FAIL.

### L2 — Transcript search narrows the library, highlights, and seeks [BLOCKING]

Preconditions: Have at least two transcribed recordings. Identify a word or short phrase that appears in exactly one recording's transcript text and does not appear in any recording's name.

Steps: Type that phrase into the library search box and wait for the debounced transcript search to finish. Open the matching row and observe the transcript view, then click the highlighted match's timestamp. Separately, search a word that matches only a recording's name and not its transcript.

Objective check: for the transcript-only phrase, only the one recording remains in the library list, and its row shows a match count plus a timestamped snippet around the first match; opening it sets the transcript view's search box to the same query, highlights the match(es), and Prev/Next navigate between them; clicking the highlighted match's timestamp seeks and plays from that point. For the name-only search, the matching row shows no match count or snippet.

Subjective check: the snippet text plausibly surrounds the search term, and the highlight/seek behavior feels the same as using the in-transcript search directly.

Record: search phrase, matching recording id, row match count/snippet text (record only the snippet shown, not additional transcript text), name-only-match row's snippet absence, PASS/FAIL.

### L3 — Tag filters narrow the library and combine with search [BLOCKING]

Preconditions: Have several recordings tagged with at least two distinct tags, with some overlap; include at least one transcribed recording among them.

Steps: Select one tag filter chip, then a second. Note the resulting recordings and each chip's displayed count. Combine a tag selection with a search query. Then, without restarting WhisperDesk, transcribe a new recording (or edit and save an existing transcript) so it contains a word not previously indexed, and search for that word.

Objective check: selecting one chip shows only recordings carrying that tag, matching the chip's count; selecting a second chip is any-of (the result set grows to recordings carrying either tag); combining a tag selection with a search query narrows to recordings that satisfy both; the freshly transcribed or freshly edited transcript's new word is found by search immediately, with no application restart required.

Subjective check: chip counts look correct at a glance and the combination of tag filters and search behaves predictably.

Record: tag chip labels/counts selected, resulting recording set before/after combining with a query, confirmation the new/edited transcript's word was found without restart, PASS/FAIL.

### L4 — Tag manager renames and deletes across the library [BLOCKING]

Status: **NOT RUN** (written 2026-12-09).

Preconditions: At least three recordings sharing a tag, one of them also carrying a second tag.

Steps: Open Settings → Tags. Rename the shared tag (Enter to save, then once more and Esc to cancel). Rename it onto the second tag's name in a different case. Delete a tag, cancelling the confirmation once, then confirming. Keep a tag chip selected in the sidebar while renaming it. Restart WhisperDesk.

Objective check: each row shows the right recording count; a rename changes the tag on every recording at its old position; renaming onto an existing tag merges into one tag with the existing casing; cancelling the delete changes nothing and confirming removes it everywhere; the selected sidebar chip follows the rename; everything persists across the restart (`recording.json` `tags`).

Record: tags and counts before/after, PASS/FAIL.

## 0.9.0-beta.1 features

### U3 — Update check without a token [BLOCKING]

Status: **NOT RUN** (written 2026-12-09).

Steps: With no token saved, press Check for updates in Settings. Then download and install a newer release if one exists.

Objective check: the check succeeds with no token; the installer hash is verified; no token text appears anywhere.

Record: version found, PASS/FAIL.

### H1 — Global hotkeys and tray recording [BLOCKING]

Status: **NOT RUN** (written 2026-12-09).

Steps: With WhisperDesk hidden in the tray and another app focused, press Ctrl+Alt+R, speak, press Ctrl+Alt+R again. Repeat with the tray menu's Start/Stop recording. Change the record hotkey in Settings → Shortcuts, turn it off, and set it to a combination another app owns.

Objective check: each start/stop produces a normal completed recording; the changed hotkey works and the old one does not; Off disables it; an owned combination shows "Unavailable".

Record: hotkeys used, PASS/FAIL.

### H2 — Hotkey while a transcription runs [BLOCKING]

Status: **NOT RUN** (written 2026-12-09).

Steps: Start a manual transcription, hide to the tray, press Ctrl+Alt+R.

Objective check: no recording starts and the window appears with the explanation.

Record: PASS/FAIL.

### K1 — Markers [BLOCKING]

Status: **NOT RUN** (written 2026-12-09).

Steps: During a recording add markers with Ctrl+Alt+M, the Marker button and the tray item. Stop. Open the Transcript tab, click a marker, edit a label, delete one, restart, export Markdown and JSON.

Objective check: the live count matches; marker times match when they were added (within a second); ticks show on the waveform; clicking seeks; edits and deletes persist across restart (`recording.json` `markers`); exports list the markers.

Record: marker times expected vs shown, PASS/FAIL.

### C1 — Compression of old recordings [BLOCKING]

Status: **NOT RUN** (written 2026-12-09).

Steps: Note the size of the recordings folder. Launch with compression on and recordings older than 14 days present; wait for the Settings → Storage status line to report a result. Play, scrub and re-transcribe a compressed recording. Start a recording while a compression pass is running.

Objective check: old recordings' `mic`/`computer`/`mix` files are `.flac`, `recording.json` names them, no `.wav` or `.part.flac` leftovers remain, playback and transcription work, the folder is about half its size, and starting a recording stops compression immediately.

Record: folder size before/after, PASS/FAIL.

### Q1 — Batch transcription queue [BLOCKING]

Status: **NOT RUN** (written 2026-12-09).

Steps: Select three recordings and Transcribe selected. While the second runs, start a recording with the hotkey, record 30 seconds, stop. Then Transcribe all untranscribed and Cancel queue part way.

Objective check: one item runs at a time; starting the recording cancels the running item and it runs again after the recording is saved; no transcription runs during capture (check the log timestamps); cancel keeps any earlier transcript.

Record: order and statuses observed, PASS/FAIL.

### V1 — Remembered voices [BLOCKING]

Status: **NOT RUN** (written 2026-12-09).

Steps: In a transcript with speaker identification, name a computer-side speaker and press Remember. Transcribe another recording with the same person. Rename and delete the voice in Settings → Voices.

Objective check: the second transcript names that speaker automatically and nobody else gets the name; `You` is never renamed; `Voices\voices.json` contains numbers only, no audio; rename/delete persist.

Record: similarity notes (missed or wrong matches), PASS/FAIL.

## Theme and appearance

These five rows cover stage 6 of [redesign-theme-plan.md](redesign-theme-plan.md). None of them can be automated: the resource dictionaries are resolved at runtime, and a stale `StaticResource`, a missing key inside a `DataTemplate`, or a first-paint flash is visible only on screen. Do not report any of them as passed unless it was actually run.

### R1 — Each theme setting starts clean [BLOCKING]

Preconditions: Install or build the x64 Release artifact. Note the current Windows app theme in **Settings -> Personalization -> Colors**.

Steps: Set **Settings -> Display -> Theme** to **Light**, close WhisperDesk, and relaunch. Watch the window from the moment it appears. Repeat for **Dark** and for **Follow Windows**. For the **Follow Windows** run, do it once with Windows set to light and once with Windows set to dark.

Objective check: each launch paints in the expected theme with no flash of the other theme and no flash of unstyled white; the theme setting survives the restart; the day's log contains no `Error`/`Fatal` entry and no `XamlParseException`.

Subjective check: the first frame looks finished rather than half-styled, and the title bar, sidebar and content sheet agree with each other.

Record: theme setting, Windows theme where it applies, whether a flash was seen (and of what), log error count, PASS/FAIL.

### R2 — Switching themes leaves work untouched [BLOCKING]

Preconditions: A recording that already has a saved transcript with at least two speakers, and a working microphone for the capture half of the row.

Steps: Open that recording on the Transcript tab, type a search term that matches, click into a paragraph and make an edit without saving, then switch **Theme** from Light to Dark and back. Separately, start a microphone-plus-computer recording, and while it is running switch the theme twice; then stop and play the result.

Objective check: the transcript stays open with the same scroll position, the same search term and match count, and the unsaved paragraph edit still present after each switch; every surface changes theme together, with no element left showing the previous theme's colours (check in particular the speaker cards, a search-match row, a selected row, the find/replace strip and the playback bar); capture is not interrupted — `.\scripts\verify-recording.ps1 -Path "<folder>"` exits 0, source-duration spread is at most 0.5 s, and no dropout is audible at either switch point.

Subjective check: the switch feels instant and nothing has to be reopened afterwards.

Record: what survived the switch, any element that kept its old colours (name the control), verifier numbers and spread, PASS/FAIL.

### R3 — Windows theme change reaches a running app on Follow Windows [BLOCKING]

Preconditions: Set **Theme** to **Follow Windows** and leave WhisperDesk running with a transcript open.

Steps: Change the Windows app theme in **Settings -> Personalization -> Colors** from light to dark, then back, without restarting WhisperDesk. Then set WhisperDesk's **Theme** to **Light**, change the Windows theme again, and confirm WhisperDesk ignores it.

Objective check: on **Follow Windows** the app follows each Windows change without a restart and without losing the open transcript; on an explicit **Light** or **Dark** setting it does not follow Windows at all.

Subjective check: the change arrives promptly rather than on the next click.

Record: WhisperDesk theme setting, Windows change made, whether the app followed, PASS/FAIL.

### R4 — 125 % and 150 % scaling on both themes [BLOCKING]

Preconditions: A display whose scale can be changed in **Settings -> System -> Display -> Scale**. Have a recording with a saved transcript to hand.

Steps: At 125 %, restart WhisperDesk and visit the library, the recorder, a completed recording, the Transcript tab and every Settings section, in Light and then in Dark. Repeat at 150 %. Resize the window down to its minimum width at each scale.

Objective check: no text is clipped or truncated at either scale; the transcript toolbar and the find/replace strip wrap instead of cutting off their right-hand buttons; the reading column stays centred; no horizontal scrollbar appears in the transcript pane; every Settings section can be reached and read.

Subjective check: nothing looks cramped or misaligned, and icon buttons remain comfortably clickable.

Record: scale, theme, any clipped or overlapping control (name it and where), minimum-width behaviour, PASS/FAIL.

### R5 — The two hard-to-see states in both themes [BLOCKING]

Preconditions: An interrupted recording available for recovery (see row S4 for how to produce one, with **Recover interrupted recordings on startup** enabled), and a model from the Settings model manager that is not yet installed.

Steps: In Light, relaunch so the recovery notice and the **Recovered** chip appear on the recovered recording. Then start a model download and look at the in-progress row while it is still downloading. Repeat both in Dark.

Objective check: in both themes the recovery notice and the **Recovered** chip are legible against their background, and the chip is distinguishable from an ordinary tag chip; the in-progress download row shows its progress, its percentage or indeterminate state, and its Cancel action legibly in both themes; neither state shows a colour left over from the other theme.

Subjective check: the Recovered chip reads as informational rather than as an error, and the download row clearly looks in progress rather than finished.

Record: theme, chip and notice legibility, download row at a mid-download moment, any colour that looked wrong for the theme, PASS/FAIL.

## Mock fidelity and the features the mocks added

Rows R6-R12 cover [redesign-mock-fidelity-plan.md](redesign-mock-fidelity-plan.md) (stages A-E, 2026-12-08). Every screen was checked only as a headless render of `MainWindow` against the mock PNGs; nobody has yet looked at the real window, clicked through it, or listened to it. None of these rows may be reported as passed unless actually run.

### R6 — Custom title bar [BLOCKING]

Preconditions: Windows 11, Release build, a monitor at 100 % and one at 125 % or 150 % if available.

Steps: Drag the window by the title bar; double-click it to maximise and again to restore; hover the maximise button and wait for the snap-layout flyout, then pick a layout; use minimise and close; maximise and check the window's edges; start a recording and look at the title-bar chip; open Settings.

Objective check: dragging, double-click maximise/restore, minimise and close all work; the Windows 11 snap-layout flyout appears over the maximise button and snapping works; maximised content is not clipped at any edge; the chip reads **Local only** idle and red **● Recording** while recording (also on Settings); the name reads **WhisperDesk · Settings** on Settings.

Record: scale, each action PASS/FAIL, any clipping.

### R7 — Idle input meters before recording [BLOCKING]

Preconditions: A working microphone; something playing on the speakers; an application (e.g. a browser) playing audio.

Steps: On the recorder screen pick the microphone, press **Test Mic** and speak; set Computer audio to **All system audio**, then **Specific application** and pick the playing app. Note the Windows microphone-in-use indicator. Minimise the window, restore it, open Settings, return. Then press Record, record 20 seconds, stop, and play the result.

Objective check: each meter moves with its source and shows a plausible dB value; an unopenable source shows a dash, not an error; the microphone meter (and the Windows indicator) stays off until **Test Mic** is pressed, then runs until **Stop test**, 30 seconds pass, the window is minimised or another view opens; the computer-audio meter runs whenever the recorder screen is visible (log: "Input level monitor stopped"); the log shows the monitor stopped **before** the recording started; the 20-second recording is complete on both tracks with no gap at the start.

Record: devices used, indicator behaviour, log lines and timestamps, recording durations, PASS/FAIL.

### R8 — Waveform and skip on a long recording [BLOCKING]

Preconditions: A recording of 30 minutes or more.

Steps: Select it; watch the waveform appear; click and drag across the waveform; use back/forward 15 s; switch to another recording while the waveform is still loading.

Objective check: the waveform appears within a few seconds without freezing the UI; seeking lands where clicked; ±15 s moves by 15 s and clamps at the ends; switching mid-load shows the new recording's waveform, never the old one; memory does not climb by the file's size.

Record: length, load time, memory before/after, PASS/FAIL.

### R9 — Playback speed [BLOCKING]

Steps: Open a transcript with speech; play; cycle the speed button through 1.25×, 1.5×, 2×, 0.75× and back to 1.0×; at 1.5× click a timestamp; unplug or switch the output device at 1.5×.

Objective check: every rate plays at the right pace with normal pitch and no clicks or warble that makes speech hard to follow; the playing row keeps following the audio (about 60 ms early at non-1.0 rates is expected); seeking at speed lands correctly; after the device change playback resumes at the same rate; the rate resets to 1.0× after restarting the app.

Subjective check: 2× is still intelligible; 0.75× does not sound robotic beyond what WSOLA normally does.

Record: each rate's quality notes, follow behaviour, PASS/FAIL.

### R10 — Identify speakers again [BLOCKING]

Preconditions: Speaker models installed; a transcribed mic + computer recording with at least two remote speakers.

Steps: Rename one speaker; edit one paragraph without saving; change Speakers to a fixed count and choose **Identify speakers again**; cancel one run part-way; run it again to the end.

Objective check: the unsaved edit is saved first; a cancelled run leaves the transcript exactly as it was; a finished run changes only who-said-what on computer lines — every line's text, original text and timing, and every "You" line, are unchanged (compare `transcript.json` before/after); Whisper does not run (log); a renamed speaker keeps its name where it maps to the same voice.

Record: speaker counts before/after, cancel latency, the before/after comparison, PASS/FAIL.

### R11 — Click-to-edit, view original, split [BLOCKING]

Steps: Search a word that appears several times; click a paragraph, edit it, click away; press Enter/F2 on a selected row; choose **Edited · view original** and back; select a remote speaker's turn and press that speaker's split button; Save edits; reopen the recording.

Objective check: highlights show on every match with the current one stronger; clicking swaps to an edit box with the "editing · click away to keep" chip and commits on focus loss; the original view is read-only and disables Replace and Save; split moves only the selected turn to a new speaker; after reopening, the edit and the split persist and `OriginalText` is unchanged.

Record: each step PASS/FAIL.

### R12 — Side-by-side with the mocks, both themes [BLOCKING]

Preconditions: The mock canvas (<https://claude.ai/artifact/FgevuEzgCQ5PgboLMT7Mec>) open beside the app at 1360×900.

Steps: Walk boards 1-5 in Light and board 7 (and the other screens) in Dark: recorder, recording in progress, completed recording, transcript, Settings → Models and every other Settings section.

Objective check: layout, sizes, spacing, fonts (Inter), chips, buttons and colours match the mock except for the deviations listed in the plan's "As built" section.

Record: per screen, every visible difference not on the deviation list, PASS/FAIL.

## Finish

Run `.\scripts\collect-acceptance-evidence.ps1`, then copy measured numbers from its printed, ignored evidence directory into the acceptance record. Never commit audio, transcript text, model bytes, or full logs. A tag is prohibited while any blocking row is `FAIL` or `NOT RUN`.
