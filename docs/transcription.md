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
5. If the silence-detection model is installed, the track is scanned for speech regions and Whisper
   runs once per region; otherwise Whisper runs over the whole track as before (see "Silence
   detection and cleanup" below).
6. Microphone segments are labeled `You`; loopback segments are labeled `Computer`.
7. Each track's segments are passed through `TranscriptCleaner` to drop stub/duplicate/repeated/
   silence-hallucination artefacts before speaker identification ever sees them (see "Silence
   detection and cleanup" below).
8. If speaker identification is enabled, it runs on the computer/imported track's cleaned segments
   and preprocessed audio right after cleanup for that track and before the temporary file is
   deleted (see "Speaker identification" below).
9. Segments are merged by their original shared timestamps. Overlap is preserved.
10. `transcript.json` is saved atomically beside the recording metadata.
11. Successful temporary files are removed. A process crash may leave `.transcription-work`; it is safe to remove when WhisperDesk is not transcribing.

Each transcript stores schema version 2 (recording ID, generation time, model, language, duration,
status, errors, segments, and speakers). Every segment keeps both `originalText` and editable
`text`, plus an optional `speakerId`. A version-1 file (no `speakers`/`speakerId`) still loads:
`TranscriptSpeakers.EnsureConsistent` assigns each segment a source-appropriate default speaker on
load, and the file is upgraded to schema version 2 the next time it is saved.

`TranscriptSpeakers.EnsureConsistent` resets a segment's `speakerId` to its source's default only
when the id is null, or unknown to `Speakers` and inconsistent with the segment's source (a
`computer-*` id on a `You` segment, for example). An unknown id that fits its source is left as-is
and gets a new `Speaker N` entry created for it — this is how a freshly generated transcript's
diarized ids (`imported-1`, `imported-2`, …), handed to this method with an empty `Speakers` list,
become named speakers instead of collapsing onto the source default.

## Silence detection and cleanup

**Motivation**: Whisper hallucinates on non-speech audio. The owner's 2026-09-14 recording (32
minutes, Large v3 Turbo) produced 828 segments, including 148 consecutive repeats of one sentence
(`I'm happy to answer any questions.`) and roughly one `Thank you.` per 30-second silent window —
whisper.cpp's own built-in no-speech skip (`no_speech_prob > 0.6 && avg_logprob < -1.0`) does not
reliably catch this, because Whisper decodes `Thank you.` with high confidence. Checkpoint 10 adds a
voice-activity-detection gate ahead of Whisper and a pure post-filter behind it. The feature is
always on; there is no setting to disable it.

### Silence-detection (VAD) model

WhisperDesk uses the Silero VAD model that ships with Whisper.net 1.9.1
(`WhisperVadFactory`/`ggml-silero-v5.1.2.bin`), managed by `SileroVadModelManager`
(`src/WhisperDesk.Transcription/Speech/SileroVadModelManager.cs`), which mirrors
`SpeakerModelManager`'s explicit/cancellable/`.part`-staged/SHA-256-verified download pattern.

- **Path**: `%LOCALAPPDATA%\WhisperDesk\Models\vad\ggml-silero-v5.1.2.bin`.
- **Source**: Hugging Face `ggml-org/whisper-vad`, pinned to commit
  `9ffd54a1e1ee413ddf265af9913beaf518d1639b` (not `resolve/main`).
- **Size**: 885,098 bytes.
- **SHA-256**: `29940d98d42b91fbd05ce489f3ecf7c72f0a42f027e4875919a28fb4c04ea2cf` (verified 2026-09-15).
- The model is optional and downloaded only after an explicit action: **Download silence detection
  model** / **Remove silence detection model** buttons sit under the speaker-model buttons on the
  completed-recording transcription card.
- Whisper.net loads the model path through whisper.cpp's own UTF-8-aware marshalling, so (unlike
  `SpeakerModelManager`'s sherpa-onnx models) no ANSI-path guard is needed.

### Ungated fallback

When the model is not installed, transcription runs exactly as before checkpoint 10: Whisper
processes the whole track with no VAD gate, and the completion status line ends with "silence
skipping unavailable: silence detection model is not installed." A VAD detection failure (for
example, a corrupt model file) is treated as a track warning, not a track failure: it is logged, is
added to the transcript's `errors`, and transcription falls back to the ungated path for that track,
exactly like a diarization failure.

### VAD parameters

`SileroSpeechDetector` (`src/WhisperDesk.Transcription/Speech/SileroSpeechDetector.cs`) runs the
model CPU-only (it is tiny, so this is kept independent of the Vulkan/CUDA acceleration state) with:

| Parameter | Value |
| --- | --- |
| Threshold | 0.5 |
| Minimum speech duration | 250 ms |
| Minimum silence duration | 300 ms |
| Speech padding | 200 ms |

### Region building

Raw VAD spans are turned into the regions actually fed to Whisper by the pure, unit-tested
`SpeechRegions.Build` (`src/WhisperDesk.Transcription/Speech/SpeechRegions.cs`), using
`SpeechRegionOptions.Default`:

1. Each span is padded by **0.4 s** on both sides (clamped to the track's `[0, duration]` range).
2. Padded spans whose gap is **less than 1.0 s** are merged into one region unconditionally.
3. A gap wider than that still merges, up to **10 s** of bridged silence, as long as the resulting
   region stays within the **28 s** target (see "Why bridging" below).
4. Regions shorter than **0.5 s** are dropped.
5. A region longer than **60 s** is split at its largest internal VAD gap (falling back to a hard
   cut at 60 s when the contributing spans leave no internal gap), recursively, so progress stays
   granular and a single runaway hallucination cannot span an entire track. Only rule 2 can produce
   a region this long; rule 3 stops at the 28 s target.

These thresholds are constants, documented here so they can be tuned later without touching the
call sites.

#### Why bridging

whisper.cpp pads every inference call out to a full 30-second mel window, so the cost of a region is
roughly fixed regardless of its length: a 4-second region costs about what a 28-second one does.
Gating on speech alone therefore made a conversational microphone track pay one whole window per
utterance. Measured on a 39-minute recording (`whisperdesk-20261124`): the microphone track held
**5.5 minutes of speech in 85 regions** and took **14 minutes** of wall time — slower than
transcribing the untrimmed track would have been — while the computer track's 47-to-87 longer
regions ran at 1.3-1.7 speech-seconds per wall-second.

Bridging is capped at 10 s rather than left unlimited because every bridged second is silence handed
back to Whisper, which is what the gating exists to avoid. The `TranscriptCleaner` silence-phrase
blocklist still runs against the **raw** VAD spans, not the merged regions, so filler hallucinated
inside bridged silence is dropped afterwards.

### Whisper per region

When the model is installed and detection succeeds, the engine loads the track's 16 kHz mono
samples once (`Mono16kSamples.Read`, shared with `SherpaSpeakerDiarizer`) and calls
`processor.ProcessAsync` once per region on the same `WhisperProcessor`, with `.WithNoContext()` set
unconditionally on the builder. Because each region is a fresh call and no_context is set, no text
context leaks from one region into the next — this is what stops the repetition loops, since each
30-second-scale hallucination could previously condition the next window into repeating it. Segment
timestamps are offset by the region's start so they stay absolute. A track with zero speech regions
legitimately produces zero segments and the track is still reported `Complete`. When the model is
not installed or detection fails, Whisper still gets `.WithNoContext()`, but runs over the whole
track via the original `ProcessAsync(Stream)` path.

The Serilog line `Speech detection for {Source} in recording {RecordingId}: {RegionCount} region(s),
{SpeechSeconds}/{TrackSeconds} speech second(s)` is logged once per track when detection runs;
numbers only, never transcript text.

### Cleanup rules

After Whisper produces a track's segments (gated or not), the pure, unit-tested
`TranscriptCleaner.Clean` (`src/WhisperDesk.Transcription/Speech/TranscriptCleaner.cs`) applies four
rules in order, each seeing only what the earlier rules kept, before `SpeakerAssigner.Assign` runs —
so a hallucinated segment never receives a speaker id or shifts `computer-N`/`imported-N` numbering:

1. **Stub removal** — drop segments shorter than **100 ms** (timestamp-token artefacts, e.g. a
   duplicate `4.5 and 8.` a few milliseconds after the real one).
2. **Exact-duplicate removal** — drop a segment whose normalized text equals the previous kept
   segment's and whose `Start` is within **250 ms** of that segment's `End`.
3. **Repetition collapse** — for a run of **3 or more** consecutive segments with identical
   normalized text (case/punctuation/whitespace-insensitive), keep the first and drop the rest. Real
   speech essentially never repeats the same sentence three-plus times back-to-back with nothing in
   between; the observed loops were 39-148 segments long.
4. **Silence-phrase blocklist** — drop a segment whose normalized text is one of a small fixed set
   (`thank you`, `thanks`, `you`, `thanks for watching`, `subtitles by the amara.org community`,
   `bye`, or empty text) **only when** VAD spans are available for the track **and** no VAD span
   overlaps that segment — i.e. the VAD heard no speech there. This is the load-bearing invariant: a
   real "Thank you." spoken during a VAD-confirmed speech region is never removed on text alone, and
   with no VAD available at all (model not installed, or detection failed) the blocklist does not
   apply.

Drop counts (never the text) are logged once per track:
`Transcript cleanup for {Source} in recording {RecordingId}: {Stubs} stub(s), {Duplicates}
duplicate(s), {Repeats} repeat(s), {SilencePhrases} silence phrase(s) dropped ({TotalDropped}
total)`.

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
- **Chunk-parallel diarization with global re-clustering (checkpoint 8b)**: checkpoint 8's diarizer
  called sherpa-onnx's `OfflineSpeakerDiarization.ProcessWithCallback` once on the whole utterance.
  That call is effectively single-core (the configured thread count only sets ONNX Runtime intra-op
  threads on small models) and, because the C API documents that the progress callback's return
  value is ignored, it cannot be aborted once started — a cancel had to wait for the entire pass to
  finish. `SherpaSpeakerDiarizer` now:
  1. Splits the 16 kHz mono samples into fixed `AudioChunker` windows (180 s each; a trailing
     remainder shorter than 60 s is appended to the previous chunk instead of forming its own).
  2. Diarizes chunks **in parallel** with `Parallel.ForEachAsync`, `MaxDegreeOfParallelism = workers`
     where `workers = clamp(resolvedThreadCount, 1, chunkCount)` — the same thread count the
     "Transcription / speaker-identification threads" setting already resolves for Whisper. Each
     worker owns its own `OfflineSpeakerDiarization` and `SpeakerEmbeddingExtractor` instance
     (`NumThreads = 1` each; neither native type is documented thread-safe, so instances are never
     shared across threads).
  3. For each `(chunk, local speaker)`, builds one embedding via `SpeakerEmbeddingExtractor`
     (concatenating that local speaker's longest spans first, capped at 30 s of audio) and
     L2-normalizes it.
  4. Re-clusters all embeddings **globally** and **mass-aware** with `SpeakerClusterer` (pure C#,
     average-linkage agglomerative clustering on cosine distance). Each embedding is weighted by its
     seconds of speech, and a cluster is **substantive** iff its total weight is at least
     `minClusterWeight = clamp(5% of total speech seconds, 1 s, 15 s)`. For a fixed requested count
     `k`, the dendrogram is walked to the coarsest cut that has at least `k` substantive clusters;
     every non-substantive cluster at that cut is absorbed into its nearest substantive cluster, and
     any extra substantive clusters beyond `k` are merged down to `k`. Auto mode keeps its existing
     distance-threshold stop and then applies the same non-substantive-cluster absorption afterward.
     This replaces a plain average-linkage cut at `k`, which had no concept of how much audio a
     cluster actually represented.

     **Measured 2026-09-12** (owner's real ~30:12 two-person imported recording, 6 workers):
     Fixed(2) at matchThreshold 0.8 finished in 4m13.4s with clusters of 799.4 s (91 spans) and
     811.2 s (134 spans) of speech; assigning against the saved 507-segment transcript gave 211 and
     296 segments per speaker. Auto at threshold 0.8 finished in 4m23.6s with 1 substantive cluster
     of 1603.2 s (190 spans) — fewer than the pre-fix "4 speakers" measurement below, because that
     measurement counted raw cluster labels rather than mass; absorption now merges the small
     non-substantive clusters into the one cluster that already contained both real speakers merged
     together at that threshold.
  5. Merges adjacent same-speaker spans across a chunk boundary when the gap is under 0.5 s, healing
     cuts the chunking introduced.

  `SpeakerAssigner` and everything downstream is unchanged: the diarizer still returns one
  `IReadOnlyList<SpeakerSpan>` sorted by start.
- **Why the cut became mass-aware (2026-09-12)**: the owner requested exactly 2 speakers on a real
  ~30-minute two-person imported recording. The diarizer's log line reported "100 local -> 2 global
  speakers", but `transcript.json` attributed all 507 segments to a single speaker (`imported-1`).
  Root cause: a plain average-linkage cut at `k=2` has no notion of how much speech each side
  represents. One outlier embedding — a roughly 0.3 s noise "speaker" — formed its own cluster, so the
  `k=2` cut was `{all real speech}` vs `{that outlier}`; no Whisper segment overlapped the outlier's
  sliver best, so the second speaker id was never assigned to any segment. The earlier checkpoint 8b
  claim that "Fixed(2) produced the correct 2 speakers" (see the wall-clock measurement above) counted
  **distinct cluster labels**, not the **mass** (seconds of speech) behind each label, so it did not
  catch this case.
- **`SpeakerSeconds` logging and fewer-than-requested Warning**: the diarizer's "finished" Information
  log line gains a `SpeakerSeconds` int array — one entry per output speaker, its seconds of speech —
  so a support log shows the same mass imbalance without needing the transcript itself. When fewer
  substantive speakers than requested were found, the diarizer logs a Warning. Separately,
  `WhisperNetTranscriptionEngine` logs, after segment-to-speaker assignment, how many distinct
  speakers actually received at least one segment versus the requested count, catching cases (like
  this one) where clustering reports the right count but assignment still collapses onto fewer. Logs
  never contain audio or transcript text.
- **Status message**: when speaker identification is on, the speaker models are installed, and the
  user requested a specific count, `TranscriptionViewModel` counts the distinct speaker ids actually
  present on the diarized track's segments; if that count is greater than zero but less than the
  requested count, it appends `"Only {found} of {expected} expected speakers could be told apart."` to
  the completion status message, so the shortfall is visible without reading logs.
- **Speaker count options**: the dropdown offers Auto and **1** through 8. `1` forces every
  embedding on the diarized track into a single cluster, which is the right answer for a recording
  with one other participant (a presentation, a one-on-one where only the far end is on the computer
  track): Auto and `2` both tend to split one real voice into two, since Auto over-segments and a
  requested count of 2 is honoured by cutting the dendrogram until two substantive clusters exist.
  `SpeakerClusterer` already handled `exactCount: 1` correctly; only the dropdown was missing it.
- **Known limitation — prefer an explicit speaker count when it is known**: sherpa-onnx's own
  default clustering threshold badly over-segments real recordings (a real ~30-minute two-person
  recording produced 75 raw clusters on the old single-pass Auto path). The measured default below
  fixes the worst of this, but an explicit speaker count remains the more reliable choice whenever it
  is known.
- **Speaker match sensitivity setting**: `ApplicationSettings.SpeakerMatchThreshold` (0.3-0.9, default
  `0.8`) controls the Auto-mode merge threshold and is editable in Settings ("Speaker match
  sensitivity"); it only applies when the expected speaker count is Auto. Measured with 6 parallel
  workers against the owner's real ~30-minute (30:12) two-person recording (the true speaker count is
  2; every run found the same 100 local, pre-reclustering speakers):

  | Threshold | Speakers found | Wall-clock |
  | --- | ---: | ---: |
  | 0.4 | 37 | 3m19.7s |
  | 0.5 | 23 | 3m19.9s |
  | 0.6 | 17 | 3m20.3s |
  | 0.7 | 11 | 3m20.4s |
  | 0.8 | 4 | 3m20.3s |

  **None of these five thresholds produced the true 2 speakers** — Auto mode over-splits this
  recording at every tested value, though far less severely than checkpoint 8's un-reclustered
  single-pass result (75 raw clusters). `0.8` (4 speakers) is the closest to 2 among the tested
  values, so it is the new default; this is reported plainly as a real, unresolved limitation, not a
  fix — an explicit speaker count remains the more reliable choice whenever it is known. Wall-clock
  is effectively flat across thresholds because only the fast final re-clustering step differs
  between them; the chunk diarization/embedding work dominates and is identical.
- **`WindowShiftRatio` measurement**: the pyannote segmentation window shift ratio stays at sherpa's
  default `0.1` (90% overlap). At the chosen threshold (0.8), `0.25` finished in 1m29.4s versus
  0.1's 3m20.3s (about 2.2x faster) but changed the result to 5 speakers instead of 4 — since the
  plan's bar was "at least 2x faster **with the same speaker count**," and the speaker count changed,
  `0.1` is kept. Not exposed in the UI.
- **Failure handling**: a diarization failure is not a track failure. The Whisper text is kept, and
  `"{track} speaker identification failed: {message}"` is appended to the transcript's errors
  (reported as `Partial`, matching the existing partial-source contract).
- **Cancellation**: the diarizer checks the cancellation token before every chunk and before every
  embedding computation, so a cancel takes effect within roughly one chunk's processing time per
  worker instead of waiting for the whole file — chunk-level parallelism means that is bounded by one
  chunk, not the sum of all of them. `WhisperNetTranscriptionEngine` wraps the diarize call in
  `CancellableSpeakerDiarization.RunAsync`, which races it against the cancellation token via
  `Task.WaitAsync` so the caller (and therefore the UI) returns as soon as the token is canceled, even
  while the last in-flight chunk per worker is still finishing; the abandoned task is still awaited by
  a background continuation (never left as an unobserved task exception) and its outcome is logged at
  Warning. The transcription ViewModel shows "Transcription canceled. Speaker identification is
  finishing its current chunk in the background; its result is discarded." when the cancel arrived
  during this phase.
- **Logging**: `SherpaSpeakerDiarizer` logs an Information line when a diarization pass starts
  (duration, chunk count, worker count, and Fixed/Auto mode) and another when it finishes (elapsed
  time, local speaker count before re-clustering, global speaker count after). A canceled pass whose
  abandoned chunk later finishes in the background logs a Warning. Never logs transcript or audio
  content.
- **Memory**: reading the whole preprocessed track into one `float[]` up front is still bounded but
  linear — roughly 230 MB per hour of audio (16,000 samples/s × 4 bytes/float × 3,600 s) — and chunks
  are sliced from that array rather than re-reading the file (sherpa-onnx has no incremental-file
  entry point). Each of up to `workers` concurrent workers additionally loads its own copy of both
  ~43.5 MiB models (`OfflineSpeakerDiarization` and `SpeakerEmbeddingExtractor` each hold both), so
  peak native-model memory scales with the worker count (acceptable up to the 8-worker cap the
  existing thread-count resolution already applies).
- **ANSI path requirement**: sherpa-onnx marshals model paths as ANSI (`LPStr`) strings. If
  `%LOCALAPPDATA%\WhisperDesk\Models` sits under a path with characters the system ANSI code page
  cannot represent, `SpeakerModelManager` fails fast with a clear `InvalidOperationException`
  instead of letting the native call fail opaquely.
- **Editing**: see "Transcript editing" below.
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

## Transcript editing

Editing is manual, local, and never automatic. Nothing rewrites a transcript on its own.

- **What an edit may change**: a segment's `text`, only. `originalText` keeps what Whisper produced,
  `start`/`end` keep the timeline, and `speakerId` keeps the attribution, so an edited transcript
  still seeks, still exports subtitles at the right times, and can still be audited against the
  generated text. Editing never touches `mix.wav`, `mic.wav`, or `computer.wav`: redacting text does
  not remove the spoken words from the recording.
- **Where**: the Transcript tab. The Segments view edits one segment per row. The Speakers (reading)
  view edits a whole paragraph, bound with `UpdateSourceTrigger=LostFocus` so it is committed once
  when focus leaves the paragraph, not per keystroke.
- **Paragraph write-back**: `TranscriptTextEditing.ApplyTurnEdit`
  (`src/WhisperDesk.Transcription/TranscriptTextEditing.cs`) distributes an edited paragraph back
  over the segments that produced it. It rebuilds the paragraph the way
  `TranscriptSpeakers.GroupIntoTurns` does (each segment's text trimmed, blank segments skipped,
  joined with one space), takes the single changed span between the common prefix and the common
  suffix of the old and new paragraph, and maps that span back onto the segments it covers: the first
  covered segment receives the replacement text, and any further covered segment is emptied. An edit
  inside one segment therefore touches only that segment; only an edit that straddles a segment
  boundary merges text into the earlier segment and empties the later one.
- **Find and replace**: the toolbar's replacement box with **Replace** (current match) and
  **Replace all**. `TranscriptTextEditing.Replace`/`ReplaceFirst` match with
  `StringComparison.OrdinalIgnoreCase` — the same comparison the transcript view's highlighting and
  the library-wide `TranscriptSearch` index use, so highlighting and replacement always agree — and
  resume after each replacement, so a replacement containing the search text (`Jon` -> `Jonathan`)
  cannot be matched again. An empty replacement deletes the matched text, which is how a name or a
  number is redacted everywhere at once.
- **Persistence**: edits live in memory until **Save edits**, which writes `transcript.json`
  atomically through `TranscriptRepository`, sets `edited` when any segment text, speaker
  assignment, or speaker name differs from what was generated, and raises `TranscriptSaved` so the
  in-memory library search index is rebuilt for that recording. Switching recordings without saving
  discards the edits.
- **Exports after an edit**: all exports are formatted from the saved transcript, so they reflect
  edits automatically. A segment an edit emptied is skipped by every format: the text and Markdown
  formats drop it inside `GroupIntoTurns`, and SRT/VTT skip it explicitly rather than emit a
  speaker-labelled blank cue (SRT cue numbers stay contiguous).
