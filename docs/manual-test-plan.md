# WhisperDesk Phase 1A manual test plan

Before testing, build and run the x64 Release configuration. Confirm the selected endpoint names match Windows Settings. For every test, inspect the new folder under `%LOCALAPPDATA%\WhisperDesk\Recordings`, confirm `recording.json` is readable, and note any warning shown in the UI or `%LOCALAPPDATA%\WhisperDesk\Logs`.

## Test A — microphone only

1. Set Computer Audio to **None**.
2. Select a USB microphone.
3. Record for 60 seconds.
4. Speak intermittently.
5. Stop.
6. Play the recording.

Expected:

- Voice is recorded clearly.
- Duration is approximately 60 seconds.
- No system audio is present.
- `mic.wav`, `mix.wav`, and `recording.json` exist; `computer.wav` is omitted.

## Test B — all-system audio

1. Set Microphone to **None**.
2. Set Computer Audio to **All system audio**.
3. Select the current speakers or headphones.
4. Play YouTube or Spotify.
5. Record for 60 seconds.

Expected:

- System audio is recorded.
- Duration is approximately 60 seconds.
- `computer.wav`, `mix.wav`, and `recording.json` exist; `mic.wav` is omitted.

## Test C — microphone plus all system audio

1. Select a microphone.
2. Select **All system audio** and its render endpoint.
3. Play audio.
4. Speak over it.
5. Stop.

Expected:

- Both sources are audible in `mix.wav`.
- Separate `mic.wav` and `computer.wav` files are preserved.
- Both source files and the mix have effectively identical durations and remain aligned.

## Test D — process capture

1. Set Computer Audio to **Specific application**.
2. Select Chrome.
3. Play audio in Chrome.
4. Also play audio from Spotify.
5. Record.

Expected:

- Chrome is captured.
- Spotify is not captured.
- The computer meter responds to Chrome rather than Spotify.

For browser subprocess validation, open Chrome's task manager and confirm the captured tab belongs to the selected visible browser process tree. If a browser installation launches audible renderer processes outside that tree, record the browser version and process tree in the test notes.

## Test E — process silence

1. Record a selected application for 60 seconds.
2. Let the application produce no audio for the first 20 seconds.
3. Play audio for 10 seconds.
4. Remain silent for the final 30 seconds.

Expected:

- `computer.wav` remains approximately 60 seconds long.
- Captured sound appears at approximately 20–30 seconds.
- The timeline does not collapse to a 10-second file.

## Test F — long synchronization

Record microphone plus system audio for at least 30 minutes. Generate obvious simultaneous audio events near minute 1, minute 15, and minute 29 (for example, play a count-in through the selected output while making a sharp clap at the same cue).

Expected:

- Synchronization remains perceptually correct at all three checkpoints.
- `mic.wav`, `computer.wav`, and `mix.wav` have matching durations.
- Memory use remains approximately stable rather than growing with elapsed time.

## Test G — application exits

Start process capture, then close the selected application.

Expected:

- WhisperDesk does not crash.
- Existing audio is preserved.
- The microphone continues when enabled.
- The UI/log explains that the selected application exited and its remaining timeline is silent.

## Test H — microphone disconnect

Start recording with a USB microphone and disconnect it.

Expected:

- WhisperDesk does not crash.
- Previously written microphone audio is preserved.
- Another healthy computer-audio source continues when enabled.
- The failure is reported in the UI and log.

## Additional safety checks

1. Start recording and verify every source selector and history item is disabled/inert until stop completes.
2. Attempt a second start while recording through UI automation or command invocation; it must be rejected by the state machine.
3. Unplug the selected render endpoint during all-system capture; verify the same preservation and reporting behavior as Test H.
4. Terminate WhisperDesk after 30 seconds without pressing Stop (kill the process; do not press Stop). Confirm source file data grew incrementally on disk. Relaunch WhisperDesk. Expected: a startup notice reports "Recovered 1 interrupted recording"; the recording appears in the library with a **Recovered** chip; its `recording.json` shows `state: Completed`, `recovered: true`, and a recovery note in `errors`; `mix.wav` now exists; and the recording plays back for approximately the pre-kill duration. Toggling off **Recover interrupted recordings on startup** in settings and relaunching leaves the folder untouched.
5. Restart after removing a remembered microphone. Confirm it is displayed as unavailable and no different microphone is silently selected.

## Packaging checks — not yet performed

These checks require clean-machine/manual acceptance and have not been performed for the beta artifacts yet.

### Installer lifecycle

1. On a supported x64 Windows test machine, run `WhisperDesk-Setup-<version>.exe` and confirm no elevation prompt appears.
2. Launch WhisperDesk from the Start Menu shortcut.
3. Make one hardware recording, download a model, and transcribe the recording.
4. Uninstall WhisperDesk through Windows Settings.
5. Confirm `%LOCALAPPDATA%\WhisperDesk\Recordings`, `%LOCALAPPDATA%\WhisperDesk\Models`, and `%LOCALAPPDATA%\WhisperDesk\Logs` all remain intact.

### Portable build

1. On a supported x64 Windows machine without the .NET Desktop Runtime installed, extract `WhisperDesk-<version>-win-x64-portable.zip` completely.
2. Run `WhisperDesk.App.exe` from the extracted folder.
3. Confirm the main window opens and the Settings pane is usable.
