# Redesign, part 2 — make the app match the mocks exactly

Status (2026-12-08): **all five stages have landed; only the owner's on-screen review is left**
(manual rows R6-R12 in `docs/manual-test-plan.md`, all NOT RUN). See "As built" at the end.

The owner reviewed the shipped restyle
against the mocks and found that it changed the palette and radii but kept the old layout. He
asked for the app to look **100 %** like the mocks, including the new controls and the features
they draw. This plan supersedes the "deliberately not done" list in `docs/redesign-theme-plan.md`
(stage 4) and that plan's scope boundary for the work below. Everything else in that plan and in
`AGENTS.md` still applies: brushes only in `Themes/Light.xaml` + `Themes/Dark.xaml`, always
`{DynamicResource}` for theme brushes, MVVM with no business logic in code-behind, Whisper never
runs during capture, source tracks stay separate, and `Text` edits never touch `OriginalText`,
segment timings or (for text edits) speaker ids.

| Stage | What | State |
| --- | --- | --- |
| A | Foundation: Inter font, tokens, control styles, title bar, helper controls | landed `dc79b19` |
| B | Sidebar + recorder + recording-in-progress (mocks 1, 2) incl. idle meters | landed `87bcc6d` |
| C | Completed recording (mock 3) incl. waveform, ±15 s, transcription stats | landed `1f3e670` |
| D | Transcript (mock 4) incl. highlights, view original, split, re-identify, speed | landed `7da51ae` (UI), `d2bfc69` (speed, identify again) |
| E | Settings (mock 5) + dark-theme pass against mock 7 | landed `2e533b8` |

## Owner decisions (2026-12-08)

- Build these as **real, working features** (not drawings): the waveform player with back/forward
  15 s; transcript "view original", per-speaker split, and "identify speakers again" without
  re-running Whisper; playback speed; level meters on the recorder **before** recording starts.
- **Bundle Inter.** Four static TTFs (Regular, Medium, SemiBold, Bold) from Inter 4.1
  (`github.com/rsms/inter`, SIL OFL 1.1) plus its `LICENSE.txt`. These are now permitted
  committed binaries alongside the icon; `AGENTS.md` is updated in stage A to say so.
- **Keep the library sidebar** on the Transcript and Settings screens. Mocks 4 and 5 show those
  screens full-window; we restyle them to match **inside the content sheet**, beside the sidebar.
- Implementation by Sonnet subagents, stage by stage, reviewed by Opus between stages.

## Reference material

- Mock source (exact CSS values live here): design canvas
  <https://claude.ai/artifact/FgevuEzgCQ5PgboLMT7Mec>, files `project/*.dc.html`.
  Session copies: `C:\Users\jeffg\AppData\Local\Temp\claude\s\398651082303\scratchpad\claude-0\a\00000000-0000-0000-0000-000000000000\scratchpad\artifact-files\76e952b3-1ae2-40c5-8cef-3b743ccc6a25\project\`.
- Rendered references (1360×900, headless Chrome):
  `C:\Users\jeffg\AppData\Local\Temp\claude\s\398651082303\scratchpad\mock-png\{Main,Recording,Review,Transcript,Settings,System,Dark}.png`.
  Rendering artefact to ignore: `<button>` elements with inline text in the sidebar (tag filter
  chips, "Clear filters", "Refresh", the New recording / Import labels) render at the browser's
  default 16 px; the intended sizes are the CSS ones (chips 11 px, buttons 13 px).
- The scratch folder is not durable. To regenerate: `read_file` the artifact's `project/*.dc.html`
  with the artifacts connector, then
  `chrome --headless=new --hide-scrollbars --window-size=1360,900 --screenshot=X.png file:///…/Main.dc.html`.

Mock boards: 1 Main (library + recorder), 2 Recording, 3 Review (completed recording),
4 Transcript, 5 Settings (Models section), 6 System (style sheet), 7 Dark (board 1, dark palette).

## Design tokens (from the mock CSS)

Typography — `Inter` everywhere (`FontFamily="pack://application:,,,/Assets/Fonts/#Inter"`),
falling back to `Segoe UI Variable Text, Segoe UI`. Every time, duration, size, dB and counter uses
`Typography.NumeralAlignment="Tabular"` (the mock's `.mono` class is Inter with `tnum`, not a
monospace face).

| Role | Size / weight |
| --- | --- |
| Screen title (`h1`) | 23 / SemiBold (22 on completed + settings), letter-spacing −.01em (skip) |
| Body, controls, list titles | 13 (list title SemiBold) |
| Meta line | 11.5, `#78736E` |
| Section label (`.lbl`) | 11 / SemiBold / UPPERCASE / tracking .08em / `#7D7872` |
| Chip | 11 / Medium (Settings: 10.5 SemiBold) |
| Transcript paragraph | `TranscriptFontSize` (default 15.5) at line-height 1.72 |
| Record timer | 72 / SemiBold, line-height 1 |

Shape — radius 10 compact controls, 11 standard controls, 12 list rows / icon buttons / segmented
track, 14 cards, 18 the content sheet, 999 pills and transport. Control heights: standard 40
(button, field, combo), compact 36 (transcript toolbar), small 34 (settings) / 28 (in-row
"Add speaker", "Newest ▾"), icon button 44 (title bar) / 36 (toolbar) / 28 (in-card).

### Light values (add a keyed brush for each role in **both** theme files)

| Role | Light | Dark (from board 7, or derived) |
| --- | --- | --- |
| Shell / sidebar ground | `#F2F1ED` | `#141413` |
| Sheet / card | `#FFFFFF` | `#1C1C1B` |
| Sheet border | `#E8E6E1` | `#2E2D2A` |
| Inner card border | `#ECEAE5` | `#2E2D2A` |
| Footer-strip divider | `#F0EEEA` | `#262522` |
| Control fill | `#FFFFFF` | `#232220` |
| Control border | `#E2DFD9` | `#38362F` |
| Control hover | `#F6F5F2` | `#2B2A26` |
| Control text | `#2B2926` | `#E8E5DF` |
| Icon / ghost hover | `#EDEBE6` | `#262522` |
| Icon foreground | `#4A4744` | `#BDB8B0` |
| Primary button fill / hover | `#5B50D6` / `#4C42C2` | `#6F63E6` / `#7D72EC` |
| Segmented track | `#EDEBE6` | `#211F1D` |
| Segmented selected | `#FFFFFF` + shadow 0 1 2 rgba(26,25,23,.10) | `#312F2B`, no shadow |
| Segmented text / selected text | `#615D59` / `#1A1917` | `#A09A92` / `#F3F1EC` |
| List row hover | `#EDEBE6` | `#232220` |
| List row selected | `#FFFFFF`, border `#E2DFD9`, shadow 0 1 2 rgba(26,25,23,.06) | `#1C1C1B`, border `#38362F` |
| Ink / muted / label / faint / timestamp | `#1A1917` / `#78736E` / `#7D7872` / `#908B85` / `#A09A93` | `#F3F1EC` / `#A09A92` / `#A09A92` / `#8A847C` / `#8A847C` |
| Neutral chip | `#F1EFEA` on, `#615D59` text | `#262522` / `#B7B1A8` |
| Accent chip (Transcribing, tags, "On", Default) | `#EBE8FA` / `#4238B5` | `#2A2648` / `#B3AAF7` |
| Success chip (Transcribed, Ready, Installed, Done) | `#E4F2EC` / `#15614A` | `#1E3329` / `#86CFAC` |
| Warning chip (Recovered) | `#FBEFE3` / `#7A4A12` | `#38291A` / `#DDA86A` |
| Amber chip (Recommended on GPU, view original) | `#FBF3E3` / `#7A5A12` | `#33291A` / `#DDB86A` |
| Danger chip (Recording) | `#FBEAE8` / `#93271E` | `#3A1E1B` / `#F0A39A` |
| Computer chip (Specific application) | `#E2F0F0` / `#0C5B51` | `#17302D` / `#7FCFC2` |
| Danger outline button | border `#EFD3CF`, text `#93271E` | border `#5A2A25`, text `#F0A39A` |
| Live recording card | border `#F0C8C3`, fill `#FDF4F3`, meta text `#93271E` | border `#5A2A25`, fill `#2A1A18`, `#F0A39A` |
| Search snippet | fill `#FAF6E8`, text `#615D59`; mark `#F5E2A3` / `#4A3B10` | `#2A2619` / `#CFC9C0`; mark `#5C4A16` / `#F3E7C4` |
| Transcript current / other match | `#F5E2A3` / `#F7EFD4` | `#5C4A16` / `#3A3016` |
| Toolbar + side panel ground (transcript) | `#FBFAF8`, divider `#EDEBE6` | `#191918`, `#2E2D2A` |
| Turn hover | `#FAF9F7` | `#222220` |
| Edit focus ring | `#C9C3F0` | `#4A4390` |
| Meter / progress track | `#EDEBE6` | `#2B2A26` |
| Meter fill mic / recent bars | `#5B50D6` / `#9B93EA` | `#8E84F0` / `#5B52A8` |
| Meter fill computer / recent bars | `#0F7B6C` / `#6BB3A8` | `#4FB8A5` / `#2E6E64` |
| Waveform played / unplayed | `#E0DDF7` / `#EDEBE6` | `#36305F` / `#2B2A26` |
| Toggle switch on / off | `#5B50D6` / `#D8D4CD`, knob `#FFFFFF` | `#8E84F0` / `#4A4741`, knob `#F3F1EC` |
| Transport play (filled) | `#1A1917`, icon `#FFFFFF` | `#F3F1EC`, icon `#141413` |
| Record button | `#C0392F`, shadow 0 6 18 rgba(192,57,47,.28) | `#E0594C` |
| Speaker colours 1/2/3 | `#5B50D6` / `#0F7B6C` / `#B06A1E` (name text `#4238B5` / `#0C5B51` / `#8A4B10`) | lift for contrast |
| App mark bars | `#5B50D6` ×2, `#9B93EA` ×2 | `#8E84F0` ×2, `#5B52A8` ×2 |

Reuse existing keys where the value matches (`WindowBrush`, `CardBrush`, `AccentBrush`, …) and
retune ones that drifted; name new keys for their **role** (`ChipSuccessBrush`,
`ChipSuccessTextBrush`, `LiveRecordingCardBrush`, …), never their hue. `ThemeDictionaryTests`
fails if a key exists in only one theme or a literal colour appears in a view.

## Cross-cutting rules for every stage

1. Read `AGENTS.md`, this plan, the stage's mock HTML **and** PNG before editing. Match the mock's
   spacing (padding/margins/gaps are in the HTML inline styles) — not approximately, exactly,
   unless a line below records a deliberate deviation.
2. No control or command is removed. Things the mocks omit still exist, placed where noted.
3. Sample data in the mocks (names, "Shure MV7", "Zoom Meetings", percentages) is illustrative;
   bind to the real view-model values.
4. New logic goes in view models or services with hardware-free xUnit tests. View-only helpers
   (attached properties, small controls) live in `src/WhisperDesk.App/Controls/`.
5. End every stage with the validation in `AGENTS.md` (restore, Release x64 build with **zero
   warnings**, all tests), `git diff --check`, and the WPF startup/shutdown smoke test (launch the
   built exe, confirm a window titled "WhisperDesk", `CloseMainWindow()`, then check the newest
   `%LOCALAPPDATA%\WhisperDesk\Logs\whisperdesk-*.jsonl` for errors). Also capture a screenshot of
   the running window at 1360×900 (PowerShell `CopyFromScreen` on the window rect) to
   `C:\Users\jeffg\AppData\Local\Temp\claude\s\398651082303\scratchpad\app-png\stage-<X>.png` and
   compare it with the mock PNG. Report what matched and what did not. Never claim a manual or
   hardware row passed; the recording, completed and transcript screens cannot be reached by the
   smoke test, so say so.
6. Do **not** commit. Opus reviews the diff and commits each stage.
7. Do not touch `.claude/`, never run `git clean`, never change `/models/` in `.gitignore`.

## Stage A — foundation

1. **Inter.** Copy `Inter-Regular.ttf`, `Inter-Medium.ttf`, `Inter-SemiBold.ttf`, `Inter-Bold.ttf`
   and `LICENSE.txt` from `C:\Users\jeffg\AppData\Local\Temp\claude\s\398651082303\scratchpad\inter\`
   to `src/WhisperDesk.App/Assets/Fonts/` (rename the licence `Inter-OFL.txt`). Add them as
   `<Resource>` items; also copy the licence to the publish/installer output if the installer
   lists third-party notices (check `scripts/` and the Inno script). Set the base `Window` style's
   `FontFamily` to `pack://application:,,,/Assets/Fonts/#Inter, Segoe UI Variable Text, Segoe UI`
   (verify the family name WPF reports is "Inter"). Use static TTFs, not `InterVariable.ttf` — WPF
   does not drive variable-font axes. Update `AGENTS.md`'s committed-binary rule and
   `.gitignore`-check that `*.ttf` is not ignored.
2. **Tokens.** Add/retune every brush in the token table, in both themes.
3. **Control styles** in `Themes/Controls.xaml` (keep `ControlTemplateTests` green and extend it):
   default `Button` 40 h / r11 / 13 Medium; `PrimaryButton`; `DangerOutlineButton` (mock 3
   "Delete", mock 6 `.btn-danger`); `CompactButton` 36 h / r10; `SmallButton` 28 h / 12 px;
   `IconButton` (ghost 44 / r12) and `IconButtonOutlined` (36 / r10, bordered); `TextBox` and
   `ComboBox` 40 h / r11 / padding 0,12 with compact variants; `SearchBox` (TextBox with a leading
   magnifier glyph, padding-left 34, and a placeholder) — placeholder via an attached
   `Placeholder` property; `Chip` styles (`Border` + `TextBlock`, 24 h, pill, padding 0,10) in
   variants Neutral, Accent, Success, Warning, Amber, Danger, Computer, and a dashed `ChipButton`;
   `SegmentedControl` (track + `RadioButton` segments, 36 h inside a 3 px padded r12 track, the
   selected segment white with the shadow); `ToggleSwitch` (a `CheckBox` style, 38×22 pill with a
   16 px knob); list-row `ListBoxItem` style (r12, padding 10,12, hover and raised-selected states).
4. **Helper controls** (`src/WhisperDesk.App/Controls/`):
   - `TrackedText` — a `FrameworkElement` that draws text with letter spacing (WPF `TextBlock` has
     none), used for every section label: 11 px, SemiBold, uppercase, 0.08 em tracking. Expose
     `Text`, `Foreground`, `FontSize`, `Tracking`; set `AutomationProperties.Name` to the text.
     Then restyle `SectionLabel` usages to it.
   - `HighlightedText` attached properties for `TextBlock`: `Text`, `Query`, `CurrentIndex` →
     rebuild `Inlines` with `Run`s, wrapping case-insensitive matches in a rounded highlight
     (`InlineUIContainer` is not needed; a `Run` `Background` is acceptable — mock radius 3 is a
     deliberate deviation if a `Run` cannot round). Put the match-splitting in a pure static
     method with unit tests (empty query, overlapping, case, punctuation, current-match index).
5. **Title bar.** `WindowChrome` (caption 44, resize border 6, glass 0, corner radius 0), the
   standard title bar removed. Row of: app mark (18×18, four rounded bars as in the mock SVG),
   "WhisperDesk" 12.5 SemiBold `#4A4744`, a state chip — "Local only" (neutral) when idle,
   red "● Recording" (danger chip with a 7 px red dot) while recording; on Settings the name reads
   "WhisperDesk · Settings" and the chip hides (mock 5). Right: minimise / maximise-restore /
   close as 44×44 ghost icon buttons with the mock's 12 px glyphs (close hover red, the Windows
   convention). Mark the caption buttons `WindowChrome.IsHitTestVisibleInChrome="True"`. Keep
   Windows 11 snap layouts: hook `WM_NCHITTEST` and return `HTMAXBUTTON` over the maximise
   button (view plumbing in code-behind is acceptable here; keep it in a small helper class).
   When maximised, inset the root by the resize border so content is not clipped. The old
   "WhisperDesk / Local only" text at the top of the sidebar is removed (it moves here).
6. Content sheet: `Margin="0,0,12,12"` (mock: sidebar padding 0 12 12, sheet margin 0 12 12 0),
   radius 18, border `#E8E6E1`. Sidebar 312 wide with padding `12,0,12,12`.

Done when: the app starts in Inter, the title bar matches the top 44 px of `Main.png`, all new
styles exist with tests, both themes define every key, build/tests/smoke pass.

## Stage B — sidebar, recorder, recording in progress (mocks 1 and 2)

Sidebar (all states except recording):
- `TrackedText` "LIBRARY" (padding 0,4,0,6), then `SearchBox` "Search names and transcripts".
- Row: left the search status in 11.5 muted, formatted like the mock
  (`3 of 24 match “aluminum”`; when not searching show the library count, e.g. `24 recordings`);
  right a `SmallButton` showing the current sort ("Newest ▾") that opens a `ContextMenu` of
  `SortOrders` (keep `LibrarySortOrder` binding). The old full-width sort `ComboBox` goes.
- Tag filters as chips with `gap 6` in a `WrapPanel`: selected = accent chip SemiBold with " ×",
  unselected neutral; "Clear filters" is a transparent text chip shown when any filter is selected.
- Rows (`ListBoxItem` list-row style, gap 2): title 13 SemiBold; meta `30 Nov 15:31 · 5m 09s`
  (11.5 muted, tabular — change `DateLabel`/`TimeLabel` composition in the VM if needed, keep
  "Today"-style labels only if the mock format can't express them — mock uses `d MMM HH:mm`);
  chip row (margin-top 7, gap 6): status chip — Transcribed (success), `Transcribing 62%`
  (accent; live progress for the recording being transcribed, otherwise "Transcribing"),
  Recovered (warning), "No transcript" (neutral) — then one neutral chip per tag and an
  "Imported" neutral chip for imports; search snippet (margin-top 7, padding 5,7, r7, snippet
  fill) with the query highlighted via `HighlightedText`. Selected row is raised (white, border,
  shadow), not tinted.
- Footer (border-top `#E2DFD9`, margin 8,4,0, padding-top 10, gap 6): full-width
  `PrimaryButton` "+ New recording" with a 70 %-opacity "Ctrl+N" hint, then a row of
  "Import audio or video…" (fills) and a 40×40 outlined gear `IconButton` (Settings, F1; tooltip
  "Settings and diagnostics (F1)"). Remove the old "⚙ Settings" button and the "stays on this PC"
  line (that message now lives in the recorder footer).

Recorder (content sheet, mock 1):
- Header padding 26,32,18: "New recording" 23 SemiBold + subtitle "Microphone and computer audio
  are kept as separate, time-aligned tracks." Right: success chip "Ready" (use the VM's ready
  state; show "Not ready" neutral when `CanRecord` is false).
- `ErrorMessage`, `SelectionNotice`, `RecoveryNotice` (not in the mock, must stay) render as
  slim banners directly under the header.
- Cards (padding 0,32, gap 14; card border `#ECEAE5`, r14, padding 18,20):
  - MICROPHONE: `TrackedText` + chip ("On" accent when a mic is selected, "Off" neutral when
    none), `ComboBox` full width, meter row (margin-top 12): dB label (11, faint, width 34,
    `−18`) + 6 px pill meter in accent. Keep "Refresh" (devices) — put it beside the combo as in
    the computer card.
  - COMPUTER AUDIO: `TrackedText` + computer chip showing the mode name; `SegmentedControl`
    None / All system audio / Specific application (bound through `EnumToBoolean`); then for
    Specific application the app combo + "Refresh" (applications) in one row; for All system
    audio the "Output device" combo (not in the mock; same row shape, no Refresh); meter row in
    computer teal.
- Centre (fills): 92 px circular record button (danger fill, shadow, 30 px white dot) +
  "Start recording" 14 SemiBold + "Ctrl+R" 12 faint. Disabled when `!CanRecord`.
- Footer strip (border-top `#F0EEEA`, padding 12,32): left `%LOCALAPPDATA%\WhisperDesk\Recordings`
  (11.5 faint tabular), right "Transcription runs after the recording stops, on this PC."

**Idle input meters (new feature).** Add to `WhisperDesk.Audio` an `IInputLevelMonitor`
(`InputLevelMonitor`) that opens the selected microphone and the selected computer source
(system loopback endpoint or process loopback for the chosen application — reuse
`WasapiCaptureEndpointFactory` / the same builders `RecordingService` uses) **without writing
anything**, computes a decaying peak per source, and exposes immutable levels for the UI to poll
(the recording view's ~25 FPS timer pattern). Rules:
- It runs only while the recorder setup view is visible **and** the window is not minimised; it
  restarts when the selected mic / mode / app / output device changes (debounced ~250 ms).
- `StartRecordingAsync` must `await` the monitor's full stop **before** the recording service
  opens any capture. Add a test with fakes proving the order. The monitor must never be running
  while `RecordingState` is Recording/Stopping.
- Failures are logged once and shown as an em-dash meter, never as an error banner; a device that
  cannot be opened must not block recording.
- dB label: `20·log10(peak)` rounded, floor at −60 (show "−∞" or "—" for silence); pure function
  with tests.
- Note for the owner (put in PROJECT_STATUS): Windows shows the microphone-in-use indicator while
  the recorder screen is open, because the meter is listening.

Recording in progress (mock 2):
- Title-bar chip turns to red "● Recording" (stage A hook).
- Sidebar: "LIBRARY" label, then the live card (border/fill from tokens, r12, padding 12): 8 px red
  dot + current recording name 13 SemiBold; below `Capturing · mic + <app or output name>` 11.5
  tabular in danger text. The list beneath at opacity .55 and not interactive; the footer is
  replaced by the note "The library is read-only while a recording is running, so nothing can
  touch the files being written." (11.5 faint, border-top). Keep existing enable/disable logic.
- Sheet, centred column (padding 0,48): danger chip "● Recording" (margin-bottom 18); timer 72
  SemiBold tabular; subtitle "Two tracks, one shared clock — mic.wav and computer.wav stay
  aligned." 13 muted; meters block 560 wide, margin-top 40, gap 22. Each meter: header row with a
  coloured `TrackedText` "MICROPHONE — <device name>" (accent text) / "COMPUTER — <app or device
  name>" (computer text) and right `−14 dB` (11.5 muted tabular); below, a 46 px tall bar graph
  of 20 bars (gap 3, r2, bottom-aligned) showing the **recent level history** — the view model
  keeps a ring buffer of the last 20 samples taken every ~120 ms; the newest 3 bars use the
  lighter "recent" colour. Hide a meter whose source is off.
- Keep (not in the mock): `RecordingAlertText` banner above the timer, each source's
  `LiveSourceDeviceRow` (device + "Switch…" picker) directly under its meter, `StatusMessage`,
  auto-stop remaining if shown today.
- Stop: danger pill 56 h, padding 0,30, 15 SemiBold, 15 px white rounded square + "Stop
  recording" + 75 %-opacity "Ctrl+S", shadow; margin-top 44.
- Footer strip: "Written incrementally · 48 kHz · stereo · 32-bit float" left, "Whisper stays off
  until capture ends." right.

## Stage C — completed recording (mock 3)

Sheet header (padding 22,32,0):
- Title 22 SemiBold + 34×34 ghost pencil `IconButton`. Clicking it swaps the title for an inline
  `TextBox` bound to `RecordingName` (Enter or focus loss commits via `RenameRecordingCommand`,
  Esc cancels). The old "Recording name" field + Rename button go.
- Meta line 12.5 muted tabular: `30 Nov 2026, 15:31 · 5m 09s · mic + Zoom Meetings · 3 speakers`
  — compose in the VM from metadata (sources: "mic", "system audio" or the app name; imports
  show "imported <file>"), speaker count only when a transcript exists.
- Right (gap 6): "Open folder", "Export ▾" (opens a `ContextMenu` of `ExportFormats`; choosing one
  sets `SelectedExportFormat` and runs `ExportTranscriptCommand`; disabled with no transcript),
  `DangerOutlineButton` "Delete".
- Tabs: segmented track (r12, padding 3, gap 3, width-to-content) with "Recording" / "Transcript"
  segments 34 h padding 0,14, margin-top 16, left-aligned under the title.
- The old header strip with the right-hand toggles and the bottom "Open folder / Delete /
  New recording" row are removed (New recording is in the sidebar).

Body (padding 20,32,0, gap 14):
- **Player card** (inner card style): waveform 54 h of N bars (fill the width; ~1 bar per 6 px,
  gap 3, r2, vertically centred), bars before the play position in the played colour, after in
  unplayed. Clicking/dragging the waveform seeks (replaces the old `Slider`; keep the
  scrub-start/scrub-complete behaviour the slider had via the same VM calls). Row under it
  (margin-top 14): left `02:18 / 05:09` 12.5 muted tabular; centre back-15 icon button, 50 px
  filled play/pause circle (play triangle / pause bars glyph; `PlayPauseCommand`), forward-15,
  stop; right the playing file name (`mix.wav`, or the imported file) faint tabular.
- **Waveform (new feature).** `IWaveformService` in `WhisperDesk.Audio`: given a file and a bucket
  count, stream it once with `AudioFileReader` on a background task and return per-bucket peak
  (or RMS) values 0..1; cancellable when the selection changes; bounded memory (never load the
  file); cache the last result per recording id in memory only (never write files into the
  recording folder). Tests with a generated WAV fixture.
- **Skip ±15 s (new feature).** `SkipBackCommand` / `SkipForwardCommand` on the main VM →
  `playbackService.Seek(Position ± 15 s)` clamped; tests with the existing playback fakes.
- **Tags row** (gap 8): `TrackedText` "TAGS", accent chips "interview ×" (× is a small button
  running `RemoveTagCommand`), and a dashed `ChipButton` "+ Add a tag" that turns into an inline
  editable combo (`KnownTags`, Enter → `AddTagCommand`, Esc/focus loss closes). The old combo +
  Add button go.
- **Transcription card**: header `TrackedText` "LOCAL TRANSCRIPTION" + status chip on the right:
  success `Done · 5m 09s in 48s on Vulkan` when a transcript exists, accent `Transcribing 62%`
  while running, neutral "Not transcribed" otherwise. Grid of 4 equal columns (gap 12), each a
  label (11.5 muted, margin-bottom 5) over a control: Model, Language, Speakers
  (`SpeakerCountOptions`, Auto…), "Match sensitivity 0.55" over a `Slider` 0.3-0.9 step 0.05
  bound to `SpeakerMatchThreshold` (accent thumb; disabled when the count is not Auto). Row
  (margin-top 16): left a plain checkbox "Identify speakers" (the mock uses a checkbox here);
  right "Re-transcribe" + primary "Open transcript ›" when a transcript exists, or primary
  "Transcribe" when not.
  States the mock does not draw, kept in this card: selected model not installed → the primary
  becomes "Download model" (with progress + Cancel inline); progress bar + status + error lines
  while transcribing (with Cancel); speaker / silence models missing → one muted line with a
  link-button "Download in Settings → Models". The per-model and speaker/VAD download/remove
  buttons move to Settings → Models (stage E).
- **Transcription stats (new data).** Add optional `TranscriptionElapsedMs` (long?) and
  `ComputeBackend` (string?) to `Transcript`, written by the engine (time the whole
  `TranscribeAsync`; record the backend actually used — "CPU", "Vulkan", "CUDA"). Schema stays
  version 2: both are optional and older files simply show "Done". Tests for round-trip and for a
  file without them.
- Footer strip (margin-top 14): left the recording's files `mic.wav · computer.wav · mix.wav ·
  transcript.json` (only those that exist), right `Silence gating on · hallucination cleanup on`
  when the VAD model is installed, otherwise `Silence gating off — model not installed`.

## Stage D — transcript (mock 4), inside the content sheet

With the sidebar kept, the transcript pane fills the content sheet; the completed-recording header
and tabs are hidden while it shows (it has its own Back).

- **Toolbar** (ground `#FBFAF8`, bottom divider): row 1, 56 h, padding 0,16, gap 10, compact
  controls. Left: "‹ Back" (`CompactButton`, → `ShowRecordingTabCommand`, tooltip "Back to the
  recording") + title 13.5 SemiBold (trimmed) over meta `5m 09s · 3 speakers · Small.en` 11
  faint tabular. Right (gap 8): segmented Speakers / Segments (r10 track, 30 h segments, 12.5),
  checkbox "Timestamps" 12.5, `IconButtonOutlined` "A−" and "A+" (gap 3; drop the size readout
  from view but keep it as the buttons' tooltip), 1×24 divider, "Copy", "Copy plain", "Export ▾"
  (context menu of formats as in stage C), primary "Save edits". Row 2 (50 h, padding 0,16,10,
  gap 8): `SearchBox` 230 w, counter `2 of 4` 12 muted tabular, prev/next chevron
  `IconButtonOutlined`s, 1×22 divider, replace `TextBox` 230 w placeholder "Replace with…",
  "Replace", "Replace all", spacer, then the view-original chip (below). Both rows must still wrap
  rather than clip in a narrow window (the sheet is ~570 px at the minimum window width).
- **Reading column** (padding-top 26, centred, width 740; segments view 820): each turn is a grid
  `76 px | *`, gap 18, padding 14,16, r12, hover `#FAF9F7`. Timestamp 12 timestamp-colour
  tabular, padding-top 5 (still a seek button; hiding timestamps collapses the column). Speaker
  name 12.5 SemiBold in the speaker's text colour, margin-bottom 4. Paragraph: a `TextBlock` with
  `LineHeight = FontSize × 1.72` and `LineStackingStrategy=BlockLineHeight`, colour `#26241F`,
  search matches highlighted through `HighlightedText` (current match darker). **Click (or
  Enter/F2 on the selected row) swaps it for the existing paragraph `TextBox`** in place —
  same `Text` binding with `UpdateSourceTrigger=LostFocus`, so editing semantics are unchanged;
  while editing, the row gets the editing look (fill `#FBFAF8`, border `#E8E6E1`) and a small
  neutral chip "editing · click away to keep" right of the speaker name, and the text box shows a
  2 px `#C9C3F0` focus ring offset 6. Focus loss swaps back. Playing-row / selected-row /
  search-row states from `15d657e` stay (restyle to the tokens). Keep "Back to playing" and the
  scroll-follow behaviour intact; run its existing tests.
- **View original (new feature).** Chip on the find row: amber "Edited · view original" when any
  segment's `Text` differs from `OriginalText`; clicking toggles an `IsShowingOriginal` VM flag
  that renders turns/segments from `OriginalText`, read-only (editing, replace and Save disabled,
  chip reads "Showing original · back to edited"). Hidden when there are no edits. (Deviation:
  the mock's wording "Cleaned up" is not used because `OriginalText` is the pre-edit text, not the
  pre-cleanup text; cleanup-dropped segments are not stored.) Tests.
- **Side panel** (300 w, ground `#FBFAF8`, left divider, padding 22,18, gap 18):
  - `TrackedText` "SPEAKERS" + `SmallButton` "Add speaker". Cards (white, border, r11, padding
    8,10, gap 9): 9 px colour dot, borderless name `TextBox` 30 h SemiBold, and on the right
    either a 28×28 ghost split `IconButton` (mock glyph) or, for the microphone speaker, a neutral
    "mic" chip (20 h, 10 px).
  - **Split (new feature).** `SplitSpeakerCommand(SpeakerViewModel)`: creates a new speaker with
    the same `Source` (id `manual-N`, name from `NextSpeakerName`), and if the selected turn
    belongs to that speaker, reassigns that turn's segments' `SpeakerId` to the new speaker
    (speaker reassignment is already allowed in the segments view; text, `OriginalText` and
    timings untouched); otherwise the new speaker is simply added (same as Add speaker but
    seeded with the source). Marks the transcript dirty for Save edits. Tests.
  - `TrackedText` "RE-RUN": `ComboBox` "Speakers: Auto / 1 / 2 / …" (`ExpectedSpeakerCount`),
    "Match sensitivity 0.55" + slider (`SpeakerMatchThreshold`), full-width "Identify speakers
    again".
  - **Identify speakers again (new feature).** A `ReidentifySpeakersAsync` in the transcription
    layer that, for the computer track (or imported audio), re-runs only preprocessing to 16 kHz
    mono temp files + `ISpeakerDiarizer.DiarizeAsync` + `SpeakerAssigner.Assign` +
    `TranscriptSpeakers.EnsureConsistent` on the **existing** transcript, then saves it. Never
    runs Whisper; never changes `Text`, `OriginalText` or timings; preserves user-renamed speaker
    names where a cluster maps to the same id where possible; cancellable with progress shown in
    the panel; refused while recording; prompts first if there are unsaved edits (save them).
    Disabled with a tooltip when the speaker models are missing. Tests with a fake diarizer.
  - Foot (margin-top auto, border-top, padding-top 14): "Edits change the text only. Timings,
    speaker ids and the original Whisper output are kept in transcript.json." 11.5 faint, line
    height 1.55. Keep `TranscriptSummary` above it.
- **Playback bar** (70 h, ground `#FBFAF8`, top divider, padding 0,20, gap 16): 44 px filled
  play/pause circle with glyph, position 12.5 tabular, a 6 px pill progress (accent fill) that
  seeks on click/drag (restyled `Slider`, keep the scrub handlers), duration 12.5 faint, speed
  button "1.0×", stop `IconButtonOutlined`.
- **Playback speed (new feature).** In `WhisperDesk.Audio.Playback`, a pitch-preserving
  time-stretch `ISampleProvider` (WSOLA; written in-house — no new package, avoiding SoundTouch's
  LGPL) inserted between `AudioFileReader` and the player. `IPlaybackService.PlaybackRate`
  (0.75, 1.0, 1.25, 1.5, 2.0); the speed button cycles them and shows `1.25×`. `Position` stays
  source time (the reader's `CurrentTime`). Seeking resets the stretcher's overlap state. Device
  rebuild keeps the rate. Persist the last rate in settings? **No** — resets to 1.0× per session.
  Tests: output length ≈ input / rate (±2 %), rate 1.0 is bit-exact passthrough, seek resets.

## Stage E — settings (mock 5) and dark pass (mock 7)

Inside the content sheet (sidebar kept):
- Left nav column 240 w, padding 0,12,12: "‹ Back to library" `SmallButton` (34 h) margin-bottom
  14 (`CloseSettingsCommand`); nav items 13, padding 9,12, r10, hover `#EDEBE6`, selected white
  SemiBold with a 0 1 2 shadow; foot "Version <AppVersion> · no account, no telemetry." 11.5
  faint (version from the VM — `Directory.Build.props` stays the only source).
- Pane: title 22 SemiBold (the section name) + one-line description 13 muted (write one per
  section; Models: "Downloaded on demand into %LOCALAPPDATA%\WhisperDesk\Models. Nothing is
  bundled and nothing downloads on its own."), padding 24,30,16; section cards (inner card
  style, r14, padding 18,20, gap 14); footer strip (border-top, padding 12,30) with a
  section-specific note left and actions right (Models: "Downloads are explicit and cancellable;
  a partial file is never used." + "Open models folder" + "Copy diagnostics").
- **Models section** exactly as the mock: card "WHISPER" + "Use recommended"; rows in a grid
  `* | 90 | 120 | 190` (gap 12, padding 11,0, top divider `#F2F0EC` except the first): name 13.5
  SemiBold + inline chips (accent "Default" for the default model, amber
  "Recommended on GPU" / the existing badge/recommendation labels), description 11.5 muted; size
  12.5 muted tabular; state — success chip "Installed", neutral "Not installed", or a 6 px
  progress bar + `38%` while downloading; actions right-aligned — "Remove", primary "Download", or
  "Cancel" during a download. Per-row progress and cancel need the model-row view model to expose
  `IsDownloading`, `DownloadProgress` and a `CancelDownloadCommand`; add them (tests). Card
  "SPEAKER AND SILENCE MODELS": the same row shape for "Speaker identification (sherpa-onnx)" and
  "Silence detection (Silero VAD)" with their real sizes, states and download/remove/cancel.
- **Acceleration section**: card with header chip (accent, e.g. `Vulkan · device 0`, from the
  active backend), 3-column grid: Compute backend combo, GPU device index field, and the
  threads field; `ToggleSwitch` "Flash attention"; the CUDA pack row (status + Download pack /
  Remove / progress + Cancel) styled like a model row. Keep the restart notice and status text.
- Every other section (Transcription, Display, Library, Updates, Reliability, Storage &
  diagnostics, About) gets the same title + description + cards + footer treatment, labels via
  `TrackedText`, settings-sized (34 h) buttons, and `ToggleSwitch` for every on/off setting
  (auto-transcribe, identify speakers by default, prerelease updates, check on startup, recover
  interrupted recordings). Theme picker becomes a segmented control (Follow Windows / Light /
  Dark); default transcript view a segmented control; the sensitivity field a slider like stage C.
  Storage's three folder rows use the model-row grid.
- **Dark pass.** Switch to Dark and walk mocks 1-5 again against board 7's values; every new key
  must look right on dark. Screenshot the startup screen in dark and compare with `Dark.png`.

## Opus review checklist between stages

Diff read-through (no literal colours, no `StaticResource` theme brushes, no removed bindings or
commands, no business logic in code-behind beyond the documented title-bar hit-test helper),
build + tests + smoke re-run by Opus, screenshot compared with the mock, then commit and push with
the stage letter in the message. After stage E: update `PROJECT_STATUS.md`,
`docs/redesign-theme-plan.md` (pointer to this plan), `docs/manual-test-plan.md` (new manual rows:
idle meters incl. the mic-in-use indicator and stop-before-record ordering on real hardware;
waveform on a long recording; speed at each rate; identify-again on a real transcript; split;
view original; title bar snap layouts, maximise, high-DPI), and memory.

## As built (2026-12-08)

Each stage was implemented by a Sonnet subagent and reviewed by Opus against headless 1360×900
renders of the real `MainWindow` compared with the mock PNGs; review fixes were applied before each
commit. Every commit passed the Release x64 build with zero warnings, the full test suite (852 tests
after stage E, up from 591 after stage A), `git diff --check`, and the startup/shutdown smoke test.
No one has yet looked at the real window, clicked through it, or listened to it: rows R6-R12 in
`docs/manual-test-plan.md` are all **NOT RUN**.

Corrections to this plan found while building:

- The font URI is `/WhisperDesk.App;component/Assets/Fonts/#Inter, …`; the `pack://application:,,,`
  form silently never loads, because its commas are read as font-list separators.
- `CornerRadius="999"` draws ovals in WPF (oversized radii scale proportionally). Pills use
  `PillRadiusConverter` (radius = height / 2); a `ControlTemplateTests` check keeps "999" out.
- The mock waveform is ~18 wide blocks, not thin 6 px bars; the mock's speaker names render at the
  paragraph size (15.5), because `.turn p` out-specifies `.spk` in its CSS — the render is the target.
- The shared `TextBox` template had been applying its padding twice since stage 1+2; fixed in D1.
- Loopback endpoints report an extensible float format; `AudioLevel` resolves it (found by a real
  hardware run of the idle monitor).

Deliberate deviations from the mocks:

- The library sidebar stays visible on the Transcript and Settings screens (owner decision); both
  reproduce the mock's internal layout inside the content sheet, and Settings' nav column sits on
  the shell colour inside the sheet.
- The view-original chip reads **Edited · view original**, not "Cleaned up": it shows `OriginalText`,
  which is the pre-edit text; segments dropped by cleanup are not stored.
- Search highlights are square (a WPF `Run` background cannot be rounded) and are not drawn inside
  a paragraph while it is being edited (a `TextBox` cannot highlight ranges).
- Acceleration stays its own Settings section rather than also appearing on the Models page.
- Model names use the app's display labels (e.g. "Small (English)"); a model row with two chips
  wraps them under its name.
- The red Recording chip stays visible on Settings while recording, so the indicator never hides.
- The sidebar footer follows board 1 everywhere (board 3's differs).
- Things the mocks do not draw are kept: the recording alert banner and per-source device rows, the
  output-device picker for All system audio, error/selection/recovery banners, and the
  model-not-installed / transcribing / missing-model states of the transcription card.
- At speeds other than 1.0× the reported position runs about 60 ms ahead of what is audible (the
  stretcher's lookahead).
