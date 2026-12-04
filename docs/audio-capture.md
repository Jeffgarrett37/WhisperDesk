# Audio Capture

WhisperDesk uses NAudio 3.1.0 `WasapiRecorderBuilder` instances for microphone, render-endpoint loopback, and process-tree loopback capture. The detailed synchronization design is maintained in [architecture.md](architecture.md).

All enabled sources are converted into a shared 48 kHz, stereo, IEEE-float working format and paced by one elapsed-time clock. Silence is written when a loopback source provides no packets, so source files keep matching real-world durations. Source WAVs are written incrementally and are never discarded when `mix.wav` is generated.

A device that reports more than two capture channels is folded down to stereo before it reaches the mixer (`CaptureChannelDownmixer`), because NAudio.Extras' `CaptureMixerInput` adapts only a matching channel count or mono-to-stereo. Where the format declares a speaker layout, each position folds onto the front pair at conventional coefficients and the LFE is dropped; where it does not (a microphone array's raw capsules), the channels are averaged.

## Changing devices during a recording

A source can be pointed at another endpoint while a recording runs, without touching its WAV file or the session clock. `CaptureSource.SwitchToAsync` opens the new endpoint first (a device that cannot be opened leaves the current one recording), stops the old recorder (that stop is expected and is never reported as an unexpected stop), and calls `RealtimeSourceWriter.Rebind`, which gives the same `RealtimeCaptureMixer` a new fold-down and `CaptureMixerInput` for the new endpoint's format (it may differ in sample rate or channel count) and moves the level meter with it. `mic.wav` / `computer.wav` continue, and the stopwatch-paced pump writes silence for the gap, so both tracks stay on the shared timeline. The recorder builder chains live behind `ICaptureEndpointFactory`, so a normal start, a user switch and an automatic reconnect use the same code.

Only a source bound to an endpoint can be switched: system-loopback computer audio and the microphone. Process-loopback audio follows an application, so it has nothing to switch and nothing to reconnect.

When an endpoint drops (`AUDCLNT_E_DEVICE_INVALIDATED`, or any recorder stop that nobody asked for) the source is marked disconnected, a `disconnect` entry is written to `deviceChanges`, and the drop is logged at Warning. The dropped endpoint id is probed every 2 s and, if it is active again and the user has not picked something else, capture returns to it (`reconnect`). A user pick always cancels that wait; a pick that fails keeps it. If no source is running for five continuous minutes the recording stops itself through the normal stop path with the issue `Stopped automatically: no audio source for 5 minutes.`; any live source resets the clock. `recording.json` records every change in an optional `deviceChanges` array (`source`, `offsetMs`, `deviceId`, `friendlyName`, `reason` of `user`, `reconnect` or `disconnect`), and the `microphone` / `computerAudio` blocks keep the devices the recording started with.

Physical device validation is tracked in [manual-test-plan.md](manual-test-plan.md).
