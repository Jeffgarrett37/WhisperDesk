# Local Transcription

WhisperDesk uses stable Whisper.net 1.9.1 with the `Whisper.net.Runtime` CPU backend. Transcription is optional, local, and post-recording only. The recording state machine rejects transcription while capture is preparing, recording, or stopping.

## Models

The supported first-release catalog maps directly to verified Whisper.net 1.9.1 `GgmlType` values:

| WhisperDesk choice | Whisper.net type | File |
| --- | --- | --- |
| Tiny.en | `TinyEn` | `ggml-tiny.en.bin` |
| Base.en | `BaseEn` | `ggml-base.en.bin` |
| Small.en | `SmallEn` | `ggml-small.en.bin` |
| Medium.en | `MediumEn` | `ggml-medium.en.bin` |
| Large v3 | `LargeV3` | `ggml-large-v3.bin` |

Small.en is the recommended default. Models are stored in `%LOCALAPPDATA%\WhisperDesk\Models`, never in the install directory. Downloads use Whisper.net's `WhisperGgmlDownloader`, stream to a `.part` file, support cancellation, and become visible as installed only after an atomic rename.

## Processing pipeline

1. The user selects **Transcribe** after capture and WAV finalization have completed.
2. Original `mic.wav`, `computer.wav`, and `mix.wav` remain untouched.
3. Each available source is copied through an NAudio preprocessing path to a temporary 16 kHz, mono, 16-bit PCM WAV.
4. Microphone and computer tracks are processed sequentially to limit CPU and memory pressure.
5. Microphone segments are labeled `You`; loopback segments are labeled `Computer`.
6. Segments are merged by their original shared timestamps. Overlap is preserved.
7. `transcript.json` is saved atomically beside the recording metadata.
8. Successful temporary files are removed. A process crash may leave `.transcription-work`; it is safe to remove when WhisperDesk is not transcribing.

Each transcript stores schema version 1, recording ID, generation time, model, language, duration, status, errors, and segments. Every segment keeps both `originalText` and editable `text`.

## Failure and cancellation

A failure in one source does not delete the recording or successful segments from the other source. The returned transcript is marked `Partial` with a source-specific error. Cancellation stops preprocessing or Whisper processing and preserves any previously saved transcript. Logs contain technical status but not transcript contents.

Normal unit tests do not download models. A real model download and inference remain manual acceptance tests because models are large and transcription depends on the target CPU/runtime.
