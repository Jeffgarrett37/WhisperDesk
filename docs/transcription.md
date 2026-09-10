# Local Transcription

WhisperDesk uses stable Whisper.net 1.9.1. Transcription is optional, local, and post-recording
only. The recording state machine rejects transcription while capture is preparing, recording,
or stopping.

## Compute backends

The CPU and Vulkan runtimes ship with WhisperDesk. **Auto** tries optional CUDA 13 first, then
Vulkan, then CPU. CUDA requires both the separately downloaded WhisperDesk CUDA pack and CUDA
Toolkit 13.0.1+ on the computer. The backend and Vulkan device index can be selected in Settings;
a backend change takes effect after restarting because Whisper.net chooses its native runtime once
per process. See [acceleration.md](acceleration.md).

CPU thread count is user-overridable. `0` means auto:
`Math.Clamp(Environment.ProcessorCount / 3, 4, 8)` (6 threads on the 20-logical-core reference
machine).

## Models

The catalog maps to verified Whisper.net 1.9.1 type/quantization pairs:

| WhisperDesk choice | Whisper.net type | Quantization | File | Approx. download |
| --- | --- | --- | --- | ---: |
| Tiny.en | `TinyEn` | none | `ggml-tiny.en.bin` | 78 MB |
| Base.en | `BaseEn` | none | `ggml-base.en.bin` | 148 MB |
| Small.en | `SmallEn` | none | `ggml-small.en.bin` | 488 MB |
| Medium.en | `MediumEn` | none | `ggml-medium.en.bin` | 1.53 GB |
| Medium.en Q5_0 | `MediumEn` | `Q5_0` | `ggml-medium.en-q5_0.bin` | 539 MB |
| Large v3 Turbo | `LargeV3Turbo` | none | `ggml-large-v3-turbo.bin` | 1.62 GB |
| Large v3 Turbo Q5_0 | `LargeV3Turbo` | `Q5_0` | `ggml-large-v3-turbo-q5_0.bin` | 574 MB |
| Large v3 | `LargeV3` | none | `ggml-large-v3.bin` | 3.10 GB |
| Large v3 Q5_0 | `LargeV3` | `Q5_0` | `ggml-large-v3-q5_0.bin` | 1.08 GB |

The four new Turbo/quantized files were checked against the upstream Hugging Face mirror and all
resolved successfully; no planned catalog entry was dropped. The saved default remains Small.en.
When a GPU backend is available, the UI recommends Large v3 Turbo as the best all-around choice;
CPU-only systems recommend Small.en. Large v3 is marked most accurate, and Tiny.en quickest.

Models live in `%LOCALAPPDATA%\WhisperDesk\Models`, never in the install directory. Downloads use
Whisper.net's `WhisperGgmlDownloader`, stream to a `.part` file, support cancellation, and become
visible as installed only after an atomic rename.

## Processing pipeline

1. The user selects **Transcribe** after capture and WAV finalization have completed.
2. Original `mic.wav`, `computer.wav`, and `mix.wav` remain untouched.
3. Each available source is copied through an NAudio preprocessing path to a temporary 16 kHz, mono, 16-bit PCM WAV.
4. Microphone and computer tracks are processed sequentially to limit CPU/GPU memory pressure.
5. Microphone segments are labeled `You`; loopback segments are labeled `Computer`.
6. Segments are merged by their original shared timestamps. Overlap is preserved.
7. `transcript.json` is saved atomically beside the recording metadata.
8. Successful temporary files are removed. A process crash may leave `.transcription-work`; it is safe to remove when WhisperDesk is not transcribing.

Each transcript stores schema version 1, recording ID, generation time, model, language, duration,
status, errors, and segments. Every segment keeps both `originalText` and editable `text`.

## Failure and cancellation

A failure in one source does not delete the recording or successful segments from the other
source. The returned transcript is marked `Partial` with a source-specific error. Cancellation
stops preprocessing or Whisper processing and preserves any previously saved transcript. Logs
contain filtered backend/device status but never transcript contents.

Normal unit tests do not download models or run native inference. Real model downloads, GPU/CPU
inference, and cancellation during real inference remain blocking manual acceptance tests.
