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
6. If speaker identification is enabled, it runs on the computer/imported track's preprocessed
   audio right after Whisper for that track and before the temporary file is deleted (see "Speaker
   identification" below).
7. Segments are merged by their original shared timestamps. Overlap is preserved.
8. `transcript.json` is saved atomically beside the recording metadata.
9. Successful temporary files are removed. A process crash may leave `.transcription-work`; it is safe to remove when WhisperDesk is not transcribing.

Each transcript stores schema version 2 (recording ID, generation time, model, language, duration,
status, errors, segments, and speakers). Every segment keeps both `originalText` and editable
`text`, plus an optional `speakerId`. A version-1 file (no `speakers`/`speakerId`) still loads:
`TranscriptSpeakers.EnsureConsistent` assigns each segment a source-appropriate default speaker on
load, and the file is upgraded to schema version 2 the next time it is saved.

## Speaker identification

Speaker identification is local sherpa-onnx clustering (`org.k2fsa.sherpa.onnx` 1.13.8, Apache-2.0)
run after Whisper on a track, never during capture: pyannote segmentation-3.0 finds speaker-change
boundaries and 3D-Speaker ERes2Net embeddings plus fast clustering group them into speakers.

- **Which tracks are diarized**: for a mic + computer recording, only the **computer** track is
  diarized; the microphone track is always the single known speaker `You`. An imported recording
  (single `mix.wav`) is always diarized.
- **Models**: two ONNX files under `%LOCALAPPDATA%\WhisperDesk\Models\speaker\`, downloaded once
  through the same explicit/cancellable/`.part`-staged/SHA-256-verified pattern as Whisper models
  (`SpeakerModelManager`). Combined download is about 43.5 MiB (45,586,674 bytes).

  | File | Source | Bytes | SHA-256 |
  | --- | --- | ---: | --- |
  | `pyannote-segmentation-3.0.onnx` | Hugging Face `csukuangfj/sherpa-onnx-pyannote-segmentation-3-0`, pinned to commit `9403a6902bb58e3d5ae8c7e77c3422de279db2e0` | 5,992,913 | `220ad67ca923bef2fa91f2390c786097bf305bceb5e261d4af67b38e938e1079` |
  | `3dspeaker-eres2net-base-16k.onnx` | GitHub release `k2-fsa/sherpa-onnx` tag `speaker-recongition-models` (upstream's own misspelling, not a typo here) | 39,593,761 | `1a331345f04805badbb495c775a6ddffcdd1a732567d5ec8b3d5749e3c7a5e4b` |

- **Speaker id scheme** (stable, human-readable, never GUIDs, assigned by `TranscriptSpeakers`):
  `you` for the microphone; `computer-1`, `computer-2`, ... and `imported-1`, `imported-2`, ... for
  diarized clusters, numbered by order of first appearance in time; `manual-1`, ... for a speaker
  added by hand in the UI to split a wrongly merged cluster. Default display names are `You`,
  `Speaker 1`, `Speaker 2`, ... continuing across sources within one transcript so names never
  collide; a name is freely editable afterward.
- **Assignment rule**: each Whisper segment is attributed to the diarization span with the largest
  temporal overlap (`SpeakerAssigner`); if no span overlaps at all, the span whose midpoint is
  nearest wins. **Known limitation**: a Whisper segment that spans a genuine speaker change gets a
  single dominant speaker — word-level timestamps would fix this and are a future improvement, not
  part of this checkpoint.
- **Known limitation — prefer an explicit speaker count when it is known**: with the speaker count
  left on Auto (`Clustering.NumClusters = -1`), sherpa-onnx's default similarity threshold (`0.5`)
  can badly over-segment real recordings into far more clusters than there are actual speakers (a
  real ~30-minute two-person recording produced 75 raw clusters on Auto, versus exactly 2 plausible
  ones with the count set to `2`). Until this is tuned or made adaptive, set the expected speaker
  count in the UI whenever it is known instead of relying on Auto.
- **Failure handling**: a diarization failure is not a track failure. The Whisper text is kept, and
  `"{track} speaker identification failed: {message}"` is appended to the transcript's errors
  (reported as `Partial`, matching the existing partial-source contract).
- **Cancellation**: checked before and immediately after the native `ProcessWithCallback` call; the
  sherpa-onnx C API documents that the progress callback's return value is ignored, so cancellation
  cannot abort a diarization pass already in progress.
- **Memory**: sherpa-onnx's `Process`/`ProcessWithCallback` require the whole utterance as one
  `float[]` (chunking would break clustering), which is bounded but linear: roughly 230 MB per hour
  of audio (16,000 samples/s × 4 bytes/float × 3,600 s).
- **ANSI path requirement**: sherpa-onnx marshals model paths as ANSI (`LPStr`) strings. If
  `%LOCALAPPDATA%\WhisperDesk\Models` sits under a path with characters the system ANSI code page
  cannot represent, `SpeakerModelManager` fails fast with a clear `InvalidOperationException`
  instead of letting the native call fail opaquely.
- **Grouped view**: `TranscriptSpeakers.GroupIntoTurns` collapses consecutive same-speaker segments
  into one paragraph. This single function feeds the Speaker view, the copy commands, and the
  Text/Markdown exports, so all three always agree; SRT/VTT stay per-segment (subtitle cues need
  short timing) but still show the speaker's name instead of the source enum.

## Failure and cancellation

A failure in one source does not delete the recording or successful segments from the other
source. The returned transcript is marked `Partial` with a source-specific error. Cancellation
stops preprocessing or Whisper processing and preserves any previously saved transcript. Logs
contain filtered backend/device status but never transcript contents.

Normal unit tests do not download models or run native inference. Real model downloads, GPU/CPU
inference, and cancellation during real inference remain blocking manual acceptance tests.
