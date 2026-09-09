# WhisperDesk Phase 1A architecture

## Boundaries

- `WhisperDesk.Core` owns recording states, source-selection models, metadata, settings, recording paths, and JSON persistence. It has no dependency on WPF or NAudio.
- `WhisperDesk.Audio` owns Windows endpoint/process discovery, WASAPI capture, synchronization, WAV writing, final mixing, and playback.
- `WhisperDesk.App` is a WPF MVVM shell. It maps the domain state to controls and polls immutable progress snapshots at 25 FPS. Capture callbacks never dispatch to or wait for WPF.
- `WhisperDesk.Transcription` owns local post-recording preprocessing, model management, Whisper inference, transcript merging, and transcript persistence.
- `WhisperDesk.Tests` validates state, settings, storage, format adaptation, timeline preservation, mixing, and transcription logic without physical audio hardware or model downloads.

Dependency injection is provided by `Microsoft.Extensions.Hosting`. Serilog writes JSON-lines diagnostic logs to `%LOCALAPPDATA%\WhisperDesk\Logs`; no audio content is logged.

## State and shutdown

`RecordingStateMachine` permits only explicit transitions among `Idle`, `Preparing`, `Recording`, `Stopping`, `Completed`, and `Error`. Device controls are disabled while preparing, recording, or stopping. A normal stop performs these operations in order:

1. Enter `Stopping` and freeze the shared elapsed clock.
2. Request every WASAPI source to stop and await its `RecordingStopped` event.
3. Stop the paced writer pump.
4. drain each source up to the shared target frame count, then add silence for any unavailable frames;
5. finalize and dispose source WAV writers;
6. asynchronously dispose WASAPI resources;
7. stream the source WAVs into `mix.wav`;
8. atomically replace `recording.json` and enter `Completed`.

Writers are never disposed while their capture callback can still add data. Closing the application while recording invokes this same controlled stop path.

## Capture APIs

Microphones and render devices are active MMDevice endpoints. Capture uses NAudio 3.1.0 `WasapiRecorder` instances created by `WasapiRecorderBuilder`:

- microphone: `.WithDevice(captureEndpoint).Build()`;
- all-system: `.WithDevice(renderEndpoint).WithLoopbackCapture().WithPollingSync().Build()`;
- application: `.WithProcessLoopback(pid, ProcessLoopbackMode.IncludeTargetProcessTree).WithFormat(workingFormat).BuildAsync()`.

The obsolete `WasapiLoopbackCapture` is not used. Process activation is rejected with a useful error below Windows build 19041. The running-application list contains processes with visible top-level windows, collapses duplicate executable entries, and records PID, process name, window title, display description, and executable path when accessible. PIDs are not persisted between launches.

## Working format and synchronization

Every persisted source track is 48,000 Hz, two-channel, 32-bit IEEE float. Forty-eight kilohertz is the normal Windows media mix rate; float avoids repeated integer quantization during adaptation/mixing, and stereo is immediately playable while retaining the same timeline representation for both sources.

Each enabled source owns an NAudio.Extras `RealtimeCaptureMixer` and `CaptureMixerInput`:

- `CaptureMixerInput` converts native PCM/float samples to float, converts mono to stereo or adapts other channel layouts, and inserts WDL resampling only when the source rate differs.
- Its internal capture buffer is bounded to four seconds, so memory does not grow with recording length.
- A one-frame silent input anchors every enabled source to the same requested recording start. This is required for process-only or system-only recordings where loopback may deliver no packet for many seconds.
- A single shared `Stopwatch` defines the maximum frame count that both source mixers may write. The 20 ms background pump asks NAudio's wall-clock-paced mixer for only the frames that should exist at that time. An empty loopback buffer therefore becomes timeline silence rather than a collapsed track.
- On stop, every source is completed to the exact same target frame count. A failed or unplugged source becomes silence from the failure onward while another healthy source can continue.

This deliberately does not use WASAPI packet QPC positions to correct alignment: NAudio documents that real drivers can provide inconsistent values. The implementation follows NAudio 3.1's tested wall-clock pacing, which absorbs ordinary independent-device clock drift by draining fast inputs and padding slow/starved inputs. It is perceptual long-recording synchronization, not sample-accurate studio clock recovery.

## Files and recovery

Each recording folder contains `mic.wav` when a microphone was enabled, `computer.wav` when computer audio was enabled, `mix.wav`, and `recording.json`. Source samples are written every 20 ms, buffers are bounded, and file streams are flushed every five seconds. Normal stop finalizes WAV headers. After an abnormal process crash the already-written data remains on disk, although a WAV repair tool may be needed because a final RIFF header update cannot run after a hard crash.

`mix.wav` is created without loading an entire recording into RAM. With two sources, each is multiplied by 0.5 before summation and the result is clamped to `[-1, 1]`. With one source it remains at unity gain. Source files are never removed.

Settings and metadata are serialized to a temporary file and atomically moved into place. A missing explicitly selected microphone is shown as unavailable instead of silently substituted. A missing render device uses a visible fallback and reports the change.

## Failure model

Capture sources report stop/error events independently. A selected process exit, USB microphone failure, or render-device failure cannot dispose another live source or its writer. The UI and structured log show the warning; data already written is retained. Failure to open every requested source moves the state to `Error` rather than presenting a false recording state.

## Post-recording transcription

`WhisperModelManager` manages explicit, cancellable model downloads outside the install directory. `AudioTranscriptionPreprocessor` creates temporary 16 kHz mono PCM copies without modifying source WAVs. `WhisperNetTranscriptionEngine` runs source tracks sequentially, `TranscriptMerger` preserves shared timestamps and overlap, and `TranscriptRepository` atomically persists schema-versioned JSON.

The WPF shell accesses this pipeline through interfaces and a focused `TranscriptionViewModel`. The engine checks the shared `RecordingStateMachine` before loading a model, ensuring native Whisper resources never compete with active capture. CPU inference resources are disposed after each job.

## Still out of scope for v0.1

Live transcription, cloud inference, AI summaries, translation workflows, diarization within the computer track, video, accounts, telemetry, and hardware acceleration are not implemented.
