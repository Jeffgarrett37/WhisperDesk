# WhisperDesk architecture

## Boundaries

- `WhisperDesk.Core` owns recording states, source-selection models, metadata, settings, recording paths, and JSON persistence. It has no dependency on WPF or NAudio.
- `WhisperDesk.Audio` owns Windows endpoint/process discovery, WASAPI capture, synchronization, WAV writing, final mixing, and playback.
- `WhisperDesk.App` is a WPF MVVM shell. It maps the domain state to controls and polls immutable progress snapshots at 25 FPS. Capture callbacks never dispatch to or wait for WPF.
- `WhisperDesk.Transcription` owns local post-recording preprocessing, model management, Whisper inference, transcript merging, and transcript persistence.
- `WhisperDesk.Update` owns Semantic Versioning comparison, DPAPI-protected private-repository credentials, GitHub release/asset access, installer checksum verification, and installer launch.
- `WhisperDesk.Tests` validates state, settings, storage, format adaptation, timeline preservation, mixing, and transcription logic without physical audio hardware or model downloads. It references `WhisperDesk.App` (with `UseWPF`) to exercise `MainWindowViewModel`/`TranscriptionViewModel` directly against in-memory fakes for every injected service (no hardware, network, or model download in any test).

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

Writers are never disposed while their capture callback can still add data. Quitting the application (tray **Quit**, `--quit`, Windows sign-out, or the in-app updater) while recording invokes this same controlled stop path; closing the window only hides it to the notification area and recording continues.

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

Each recording folder contains `mic.wav` when a microphone was enabled, `computer.wav` when computer audio was enabled, `mix.wav`, and `recording.json`. Source samples are written every 20 ms, buffers are bounded, and file streams are flushed every five seconds. Normal stop finalizes WAV headers. After an abnormal process crash the already-written data remains on disk, but the final RIFF header update cannot run, so `mic.wav`/`computer.wav` are left stale (usually only by the last unflushed window) and no `mix.wav` exists.

### Crash recovery (checkpoint 3)

On startup, before the library loads, `RecordingRecoveryService` scans for interrupted recordings — `IRecordingStorage.GetInterruptedAsync` returns every folder whose metadata `State` is `Preparing`, `Recording`, or `Stopping`. `Error` recordings are deliberately excluded so a handled failure's diagnostic evidence is never rewritten. For each interrupted folder:

1. `WavHeaderRepair` walks the RIFF chunk list byte-by-byte (not at a fixed offset — the IEEE-float `fmt `/`fact` chunks push `data` past byte 44), recomputes `dataSize` as `fileLength − dataPayloadOffset` rounded down to a whole 8-byte frame, and rewrites the `data` and RIFF size fields. It reports `Repaired`, `AlreadyValid` (no write), or `Unrecoverable`, and never throws for a malformed file.
2. `targetFrames = max(micFrames, computerFrames)` — the longer track is preserved in full and the shorter is silence-padded, matching the capture pipeline's existing philosophy.
3. `SynchronizedMixWriter.CreateAsync` (the exact same mixer the normal stop path uses) regenerates `mix.wav`.
4. Metadata is finalized: `DurationMs`, `MixFile`, `State = Completed`, `Recovered = true`, and a human-readable note appended to `Errors`. A folder with no usable source audio becomes `State = Error` instead of staying stuck in `Recording`.

The scan is guarded per-recording (one bad folder cannot abort the others) and as a whole in `MainWindowViewModel.InitializeAsync` (a recovery failure cannot abort startup or skip `uiTimer.Start()`). Recovered recordings surface automatically in the library with a **Recovered** chip, plus a header notice summarising the outcome. `recording.json` has no schema version and `System.Text.Json` defaults the missing `recovered` property, so older metadata stays readable.

`mix.wav` is created without loading an entire recording into RAM. With two sources, each is multiplied by 0.5 before summation and the result is clamped to `[-1, 1]`. With one source it remains at unity gain. Source files are never removed.

Settings and metadata are serialized to a temporary file and atomically moved into place. A missing explicitly selected microphone is shown as unavailable instead of silently substituted. A missing render device uses a visible fallback and reports the change.

## Failure model

Capture sources report stop/error events independently. A selected process exit, USB microphone failure, or render-device failure cannot dispose another live source or its writer. The UI and structured log show the warning; data already written is retained. Failure to open every requested source moves the state to `Error` rather than presenting a false recording state.

## Post-recording transcription

`WhisperModelManager` manages explicit, cancellable model downloads outside the install directory. `WhisperAccelerationManager` selects the process-wide CUDA/Vulkan/CPU runtime once at startup, and the optional CUDA native pack remains under per-user application data. `AudioTranscriptionPreprocessor` creates temporary 16 kHz mono PCM copies without modifying source WAVs. `WhisperNetTranscriptionEngine` runs source tracks sequentially, `TranscriptMerger` preserves shared timestamps and overlap, and `TranscriptRepository` atomically persists schema-versioned JSON.

`SpeakerModelManager` downloads and SHA-256-verifies the two sherpa-onnx speaker models the same way `WhisperModelManager` handles Whisper models. `SherpaSpeakerDiarizer` runs local pyannote-segmentation/3D-Speaker clustering on a track's preprocessed audio after Whisper for that track completes (never during capture). Since checkpoint 8b it does this in parallel: `AudioChunker` splits the audio into fixed windows, chunks are diarized concurrently (one native model instance pair per worker), one embedding per `(chunk, local speaker)` is computed via `SpeakerEmbeddingExtractor`, and `SpeakerClusterer` re-clusters those embeddings globally (exact count or an Auto-mode distance threshold) before healing spans across chunk boundaries. `WhisperNetTranscriptionEngine` wraps the diarize call in `CancellableSpeakerDiarization`, which races it against the cancellation token so a cancel returns promptly instead of waiting for the whole file. `SpeakerAssigner` attributes each Whisper segment to the diarized span with the largest overlap, and `TranscriptSpeakers` keeps `Transcript.Speakers`/`TranscriptSegment.SpeakerId` consistent and groups segments into `SpeakerTurn`s. See [transcription.md](transcription.md#speaker-identification).

The WPF shell accesses this pipeline through interfaces and a focused `TranscriptionViewModel`. The engine checks the shared `RecordingStateMachine` before loading a model, ensuring native Whisper resources never compete with active capture. Native inference resources are disposed after each job.

## Transcript experience (checkpoint 2)

`TranscriptionViewModel` exposes an `ObservableCollection<TranscriptSegmentViewModel>` bound directly into `MainWindow.xaml`. Each segment row binds a timestamp button to `SeekSegmentCommand` (which calls `IPlaybackService.Seek`), and a two-way `TextBox` on `TranscriptSegmentViewModel.Text`, which flags `HasEdit` by comparing against the immutable `OriginalText`. `SaveTranscriptCommand` recomputes `Transcript.Edited` from the segment set and persists through `ITranscriptRepository`. `SearchText` marks matching segments and `NextSearchResultCommand`/`PreviousSearchResultCommand` cycle through them with wraparound. `CopyTranscriptCommand`/`CopyPlainTextCommand` write through `IClipboardService`; `ExportTranscriptCommand` asks `IDesktopDialogService` for a destination and writes through `ITranscriptExporter`. None of this touches `MainWindow.xaml.cs`.

## Speaker view (checkpoint 8)

`TranscriptionViewModel` also exposes `ObservableCollection<SpeakerViewModel>` (editable names, writing straight through to `TranscriptSpeaker.Name`) and `ObservableCollection<SpeakerTurnViewModel>` (read-only paragraphs from `TranscriptSpeakers.GroupIntoTurns`). A `SpeakerViewModel.NameChanged` event and a `TranscriptSegmentViewModel.SpeakerChanged` event (raised when the Segments view's per-row ComboBox reassigns a segment) both trigger a turn rebuild and a search re-apply, so the Speaker view, the Segments view, and search stay in sync regardless of which one the user is editing. `IsSpeakerView` toggles between the two read-only/editable panels sharing one `ScrollViewer`; both are populated at once, so switching is instant.

## Transcript reading tab (2026-09-14)

A completed recording now has two tabs sharing one header strip: **Recording** (playback, rename, tags, model/language/speaker controls — the previous scrolling column) and **Transcript**, a full-height, full-width pane that replaces the old `MaxHeight="380"` transcript box. `MainWindowViewModel.IsTranscriptTabSelected` (with derived `IsRecordingDetailsVisible`/`IsTranscriptPaneVisible`/`IsScrollingContentVisible`) drives which one is visible; opening a recording selects the Transcript tab automatically when it already has segments, `TranscriptionViewModel.TranscriptionCompleted` (raised only for a real, non-empty transcribe run, never a load or save) jumps there the moment a transcription finishes, and `Ctrl+T` or the tab toggle switch between them at any time. The reading column is a virtualized `ListBox` (not wrapped in a second `ScrollViewer`, to keep virtualization intact — see the speaker-rename-hang fix above) so search matches, seeks, and speaker reassignment can `ScrollIntoView` the affected paragraph or segment; a right-hand panel holds the Speakers/Segments display toggle, a show-timestamps checkbox, a font-size stepper, and the existing speaker-rename rows. Each speaker gets a stable `ColorIndex` (assigned in list order, so the mic speaker `you` is always index 0) resolved to a small fixed palette by `SpeakerColorConverter`, so speaker labels are colour-coded consistently across the Speakers view, Segments view, and options panel. `TranscriptFontSize` (12-24, default 15) and `ShowTranscriptTimestamps` (default on) are the two new persisted `ApplicationSettings` fields, round-tripped the same way `TranscriptViewMode` already was.

## Recording library (checkpoint 2)

`RecordingLibraryQuery` (`WhisperDesk.Core.Storage`) is a pure, hardware-independent static resolver — mirroring `DeviceSelectionResolver` — that filters a recording set by a case-insensitive name match and orders it by `RecordingSortOrder` (`Newest`/`Oldest`). `MainWindowViewModel` keeps the full unfiltered history in memory and re-applies this query whenever the search text or sort order changes, so filtering never re-reads from disk. The chosen sort order persists through `ApplicationSettings.LibrarySortOrder`.

Renaming and deleting call the existing `IRecordingStorage.RenameAsync`/`DeleteAsync` (delete keeps its root-boundary safety check); a delete first calls the now-public `IPlaybackService.CloseAsync()` so the open `mix.wav` handle is released before the directory is removed. Import calls `IRecordingImportService.ImportAsync`, then opens the result exactly like a freshly stopped recording.

Each library row's transcription status comes from `ITranscriptRepository.TryGetStatusAsync`, which reads only the `schemaVersion`/`status` fields of `transcript.json` via `JsonDocument` rather than deserializing every segment of every recording — so populating the whole sidebar stays cheap. After a transcription completes, `MainWindowViewModel` updates the affected row directly from the in-memory `Transcript.Status` instead of re-reading the file it just wrote.

## Recording tags and transcript search (checkpoint 9)

`RecordingTags` (`WhisperDesk.Core.Models`, pure) normalizes free-form tags: trims and collapses internal whitespace, drops empties, caps each tag at 40 characters, and de-duplicates case-insensitively while keeping the first-seen casing and insertion order. `RecordingMetadata.Tags` persists the normalized list as `"tags"` in each recording's `recording.json`; a `recording.json` without the field loads with an empty list, and deleting a recording deletes its tags with it. `IRecordingStorage.SetTagsAsync` mirrors `RenameAsync`: it normalizes, saves, and reverts the in-memory list if the save fails.

`RecordingLibraryQuery` (still pure, still hardware-independent) gained an optional `selectedTags` collection and an optional `transcriptMatchIds` set. The text filter now passes a recording when its display name matches **or** its id is present in `transcriptMatchIds`; the tag filter, when `selectedTags` is non-empty, requires `RecordingTags.ContainsAny` — an any-of (OR) match across the selected tags, not an all-of (AND) match. Existing three-argument callers keep compiling against the added parameters' defaults.

`TranscriptSearchIndex` (`WhisperDesk.Transcription.Search`, registered as a singleton) holds an `ImmutableDictionary<string, IndexedTranscript>` snapshot keyed by recording id, swapped under a lock on refresh; `Search` reads the snapshot without locking. Each entry is invalidated per file by a `(LastWriteTimeUtc, Length)` fingerprint of that recording's `transcript.json`, so `RefreshAsync` only re-reads files that actually changed. Only `(segmentId, start, text)` is kept per segment — no transcript metadata or speaker names — and the index is never written to disk. Matching is an `OrdinalIgnoreCase` substring search over each segment's edited `Text` (the same field the in-transcript search already uses, not `OriginalText`). `MainWindowViewModel` refreshes the whole index in `RefreshHistoryAsync` and refreshes a single recording's entry after a transcription completes or a transcript edit is saved, so newly transcribed or freshly edited text is searchable without a restart. If a personal library ever grows past a few thousand recordings, the documented upgrade path is a persisted SQLite FTS index in place of this in-memory approach.

## Settings screen (checkpoint 3)

Settings are a fourth pane in the existing single-window, boolean-visibility shell (`IsSetupVisible`/`IsRecordingVisible`/`IsCompletedVisible`), not a separate `Window`. `MainWindowViewModel.IsSettingsVisible` gates the other three (and `IsMainViewVisible`), a sidebar-footer **Settings** button sets it, and a **Back** button clears it and persists. All values flow through the existing `JsonSettingsStore` (atomic writes, `JsonStringEnumConverter`). The transcript export format is stored as a string, mirroring `TranscriptionModel`/`TranscriptionLanguage`, so `WhisperDesk.Core` never references `WhisperDesk.Transcription`. Sample rate, channel count, bit depth, buffer durations, and mix gain are deliberately not exposed — AGENTS.md fixes them as invariants — and log retention is shown as read-only text because Serilog is constructed before settings load.

`AutomaticallyTranscribeAfterRecording` is wired in `StopRecordingAsync`, strictly after `OpenRecordingAsync`/`RefreshHistoryAsync`, and only when `TranscriptionViewModel.CanTranscribe` is already true (which requires an installed model), so it can never trigger a download and never loads Whisper during capture.

Folder opening moved out of `MainWindowViewModel` into `IDesktopDialogService.OpenFolder`/`RevealFile` (with the existing `explorer.exe /select` logic), so the recording **Open folder** command and the three diagnostics folder buttons are all testable through `FakeDesktopDialogService`.

## Shell polish (checkpoint 3)

- **Icon**: `tools/WhisperDesk.IconGenerator` (a standalone console app, deliberately outside `WhisperDesk.sln`) renders `src/WhisperDesk.App/Assets/whisperdesk.ico` with in-box WPF imaging plus a small ICO writer — no NuGet dependency. The committed `.ico` is the single permitted binary asset; the generator is why it stays auditable and reproducible. `WhisperDesk.App.csproj` wires `<ApplicationIcon>` and the window `Icon`.
- **DPI**: `app.manifest` declares `dpiAwareness = PerMonitorV2` (`dpiAware = true/PM` for downlevel).
- **Single instance**: a named `Mutex` in `OnStartup`; a second launch sets a named `EventWaitHandle` that a background listener thread in the first instance uses to restore and foreground the window, then exits. This also closes the race where two startups would recover the same interrupted folder.
- **Shortcuts**: `Window.InputBindings` — `Ctrl+R/S/P/N/I` and `F1`. Bare `Space`/`Delete` are avoided so transcript editing is unaffected.
- **Window placement**: `WindowLeft`/`WindowTop`/`WindowMaximized` persist alongside width/height. On restore, `MainWindowViewModel` intersects the saved rectangle with `SystemParameters.VirtualScreen*` and only applies it when a usable portion remains visible. `MainWindow` passes `RestoreBounds` (not the maximized bounds) on close.

## Still out of scope

Live transcription, cloud inference, AI summaries, translation workflows, video, accounts, and telemetry are not implemented.
