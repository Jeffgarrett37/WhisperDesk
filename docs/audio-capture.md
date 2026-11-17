# Audio Capture

WhisperDesk uses NAudio 3.1.0 `WasapiRecorderBuilder` instances for microphone, render-endpoint loopback, and process-tree loopback capture. The detailed synchronization design is maintained in [architecture.md](architecture.md).

All enabled sources are converted into a shared 48 kHz, stereo, IEEE-float working format and paced by one elapsed-time clock. Silence is written when a loopback source provides no packets, so source files keep matching real-world durations. Source WAVs are written incrementally and are never discarded when `mix.wav` is generated.

A device that reports more than two capture channels is folded down to stereo before it reaches the mixer (`CaptureChannelDownmixer`), because NAudio.Extras' `CaptureMixerInput` adapts only a matching channel count or mono-to-stereo. Where the format declares a speaker layout, each position folds onto the front pair at conventional coefficients and the LFE is dropped; where it does not (a microphone array's raw capsules), the channels are averaged.

Physical device validation is tracked in [manual-test-plan.md](manual-test-plan.md).
