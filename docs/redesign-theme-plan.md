# UI redesign — light theme, dark theme, and a theme switch

Status (2026-12-01): **stages 1, 2, 3, 4 and 5 have landed; stage 6 is outstanding.**

> **Superseded for layout (2026-12-08).** The owner found this restyle kept the old layout and asked
> for an exact match to the mocks. `docs/redesign-mock-fidelity-plan.md` (stages A-E, landed) now
> governs the layout and replaces this plan's stage 4 "deliberately not done" list and its scope
> boundary for that work. This plan's token rules, theme switch and stage 6 rows still apply.

| Stage | State | Commits |
| --- | --- | --- |
| 1 + 2 — token layer and control templates | landed | `9a7ff82` |
| 3 — shell and layout pass | landed | `984477e`, `8dd71d9`, `330a64b`, `d089b42` |
| 5 — the Light / Dark / Follow Windows switch | landed | `5679e4d`, `cddcab8` (default Light) |
| 4 — transcript tab | landed | `e9acd4d` |
| 6 — validation | **outstanding**: the manual rows are written (`docs/manual-test-plan.md`, rows R1-R5) but NOT RUN, and nobody has reviewed either theme on screen |

The owner's first on-screen review (2026-12-01) found two alignment defects, both fixed: the
transcript's reading measure sat on each row rather than on the list, so rows sized themselves to
their own text and centred independently; and the implicit `Button` template hard-coded its
`ContentPresenter` alignment, which collapsed every library row (a `Button` asking for `Stretch`)
to its content's width. The second dated from stage 1+2. `ControlTemplateTests` guards the button
template; the row measure has no automated guard.

Design reference (mocks, 7 artboards): <https://claude.ai/artifact/FgevuEzgCQ5PgboLMT7Mec>
— library + recorder, recording, completed recording, transcript, settings, the style sheet, and
the dark theme shown on the same screen as the light one.

Owner decisions so far (2026-12-01): lighter, rounder, Plaud/Obsidian-leaning visual direction;
accent **violet**; **both themes ship**, light and dark, behind one set of brush keys.

## Scope boundary

This is a styling and layout change. It must not touch:

- the WASAPI capture/synchronization pipeline, source separation, or the shared timeline;
- transcription, diarization, silence gating, or transcript persistence;
- any ViewModel command, state machine, storage path, or settings key other than the one new
  theme setting described in stage 5;
- `Directory.Build.props` as the sole version source.

Everything in `AGENTS.md` continues to apply, including "keep business logic out of
`MainWindow.xaml.cs`" — the theme switch is a service plus a ViewModel property, not code-behind.

## Target tokens

| Brush key | Light | Dark |
| --- | --- | --- |
| `WindowBrush` | `#F2F1ED` | `#141413` |
| `PanelBrush` (sidebar; no border, recessed) | `#F2F1ED` | `#141413` |
| `CardBrush` (the raised content sheet) | `#FFFFFF` | `#1C1C1B` |
| `BorderBrush` | `#E8E6E1` | `#2E2D2A` |
| `PrimaryTextBrush` | `#1A1917` | `#F3F1EC` |
| `SecondaryTextBrush` | `#78736E` | `#A09A92` |
| `AccentBrush` | `#5B50D6` | `#8E84F0` |
| `DangerBrush` (record + delete only) | `#C0392F` | `#E0594C` |
| `ComputerTrackBrush` (new) | `#0F7B6C` | `#4FB8A5` |

New keys the mocks need that do not exist today: `ControlBrush` (field/button fill),
`ControlHoverBrush`, `SelectionBrush` (selected library row), `AccentSoftBrush` (chip fill),
`SuccessBrush` + `SuccessSoftBrush` (Transcribed chip), `WarningSoftBrush` (Recovered chip),
`SearchHighlightBrush`, `ScrollThumbBrush`, `OnAccentBrush` (text on an accent fill).

Shape and type, applied consistently: radius 10 controls / 14 cards / 18 sheets / pill for
transport; `Segoe UI Variable Text` stays the family; timestamps and durations get
`FontFamily` numeric tabular figures where WPF allows (`Typography.NumeralAlignment="Tabular"`).

## Stage 1 — token layer (prerequisite for everything else)

1. Add `src/WhisperDesk.App/Themes/Light.xaml` and `Themes/Dark.xaml`, each a
   `ResourceDictionary` defining **every** key in the table above plus the new keys.
2. Reduce `App.xaml` to a merged dictionary (one theme dictionary + one shared
   `Controls.xaml` holding styles and templates).
3. Eliminate literal colours. Today's counts, to be driven to zero:
   - `App.xaml` — 17 literal hex values, of which `#202A36` appears 5× and `#07130F` 2×
     (`#24303E`, `#1E3A32`, `#2A3644`, `#273240`, `#1B2530`, `#3A4756`, `#173026` once each).
   - `Views/MainWindow.xaml` — 9 literal hex values (`#F2C879` ×4, `#07130F` ×3, `#1C2A22`,
     `#1B2530`, `#14211C` ×2 each, plus `#FFB3BC`, `#382128`, `#18202B`, `#121922`).
   Each becomes a keyed brush in both dictionaries.
4. Convert every `{StaticResource …Brush}` to `{DynamicResource …Brush}`. **This is the step
   that makes live switching possible**; a `StaticResource` is resolved once at load and will not
   follow a dictionary swap. It is mechanical but touches nearly every line of `App.xaml` and most
   of `MainWindow.xaml`.

Done when: the app still builds and runs, looks identical to today apart from the palette, and
`grep -oE '#[0-9A-Fa-f]{6}' src/WhisperDesk.App/App.xaml src/WhisperDesk.App/Views/MainWindow.xaml`
returns nothing outside the two theme dictionaries.

## Stage 2 — control templates

Restyle, against the new keys only, in `Themes/Controls.xaml`:
`Window`, `TextBlock`, `Button` (primary / secondary / danger / icon-only variants),
`ToggleButton` (`TagFilterToggle`, `SegmentedTabToggle`), `TextBox`, `ComboBox` + `ComboBoxItem`,
`CheckBox`, `RadioButton`, `Slider` (new — speaker sensitivity), `ProgressBar`, `ToolTip`,
`ScrollBar` + `ScrollBarThumb`, `ListBox`/`ListBoxItem` (library rows and `TranscriptListBox`),
`TagChipBorder`, `TranscriptTimestampButton`.

Two template changes beyond colour:

- corner radii move from 7/11 to the 10/14/18 scale;
- hover currently fakes itself with `Opacity="0.86"` on the chrome, which washes out on a light
  ground. Replace with an explicit `ControlHoverBrush` so hover is a colour, not transparency.

## Stage 3 — shell and layout pass

Per the mocks, in `Views/MainWindow.xaml` only:

- custom title bar (app mark, name, state chip, window buttons);
- sidebar becomes borderless and recessed on `PanelBrush`; the content area becomes a
  `CardBrush` sheet inset 12 px with radius 18;
- library rows: title / meta / status chip / tags / search-hit snippet, selected row raised
  rather than tinted;
- recorder pane: microphone card, computer-audio segmented control + process picker + refresh,
  meters, circular record button;
- completed-recording pane: header strip with rename, Recording/Transcript tabs, player with
  scrubber, tag row, transcription options grid, "Open transcript";
- settings becomes a nine-section left nav (Transcription, Display, Library, Models,
  Acceleration, Updates, Reliability, Storage & diagnostics, About) instead of one long scroll.
  **This is the only structural change in the whole plan**; every control keeps its binding.

No control is removed. The inventory the mocks were built against covers all of today's
commands — sources, tags, library search and sort, rename/delete/open folder/export, model and
language, identify speakers, speaker count and sensitivity, model manager with cancellable
downloads, VAD and speaker models, acceleration, updates, recovery, diagnostics.

## Stage 4 — transcript tab (landed)

The reading view takes the widest visual change: a 740 px measure, 15.5 px at 1.72 line-height,
timestamps moved into a left gutter column, find/replace on its own strip under the toolbar, and
the speakers panel as cards with inline rename and split. Editing behaviour is unchanged —
paragraph edits still write `Text` only, never `OriginalText`, timings, or speaker ids.

What landed:

- The toolbar is two strips. The upper one carries the Speakers/Segments segmented control, the
  timestamps toggle and the font-size stepper — moved up out of the right-hand panel — on the left,
  and Copy / Copy plain / export format / Export / **Save edits** (primary) on the right. The lower
  one is find and replace alone. Both strips are `WrapPanel`s, so a narrow window wraps them instead
  of clipping the right-hand buttons, which the old fixed 13-column grid did below roughly 1100 px.
- A turn is now its own rounded row on a 740 px centred measure (segments: 820 px, which has the
  extra speaker picker), with the timestamp in an `Auto`-width left gutter so hiding timestamps
  collapses the gutter rather than leaving a hole. The dividers are gone; hover, search-match and
  selection colours do the separating. The paragraph `TextBox` carries no fill or border until it
  takes focus, when the shared `TextBox` template outlines it in the accent colour.
- The right-hand panel is now the speakers list: one `CardBrush` card per speaker, colour dot plus a
  borderless name field, with **Add speaker** moved into the section header and the transcript
  summary pinned at the foot above a note that edits change text only.
- Transport is a pill (`TransportButton` / `TransportPrimaryButton`), play/pause filled with the
  text colour so the accent stays the colour of the thing being scrubbed. Timestamps, durations and
  the match counter use `Typography.NumeralAlignment="Tabular"`.

Deliberately not done, and why:

- **1.72 line-height is not set on the text.** WPF's `TextBox` has no `LineHeight`, and the
  paragraph must stay editable in place, so the row padding approximates the rhythm instead. Making
  this exact would mean rendering a `TextBlock` until the row is clicked and swapping in a `TextBox`
  on focus — a change to editing behaviour, which this stage may not make.
- **15.5 px is not forced.** The reading size is `TranscriptFontSize`, which the user sets with
  A−/A+ and which persists; overriding it here would fight that setting.
- **No per-speaker split button.** Nothing in `TranscriptionViewModel` splits one speaker; the
  existing manual-split affordance is `AddSpeakerCommand`, which is the header's **Add speaker**.
- **No "Re-run" block, playback-speed control or "Cleaned up · view original" chip**, all of which
  the mock shows. Speed and an original-text view have no view-model behind them at all, and moving
  the speaker-count/sensitivity controls into this pane would add controls rather than restyle them,
  which the scope boundary above reserves for a separate checkpoint.

## Stage 5 — the switch

1. `ApplicationSettings` gains `public string Theme { get; set; } = "Light";` (`"Light"`,
   `"Dark"`, `"System"`). It is one more key in the existing `JsonSettingsStore`; old settings
   files without it default to `Light`. The owner chose Light over `System` as the default on
   2026-12-01: defaulting to `System` started the application in dark on a machine set to dark,
   which no earlier build did and which is not the appearance the redesign was approved on.
2. A desktop-only `IThemeService` in `WhisperDesk.App` swaps the merged dictionary at index 0 and,
   for `System`, reads `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\
   AppsUseLightTheme` and subscribes to `SystemEvents.UserPreferenceChanged` to follow Windows
   live. Core stays WPF-free, as `AGENTS.md` requires.
3. Settings → Display gains a three-way control bound to a `MainWindowViewModel` property.
4. Apply the stored theme during startup **before** the main window is shown, so there is no
   first-paint flash.

## Stage 6 — validation

Automated, from the repository root (unchanged from `AGENTS.md`; Release x64, zero warnings):

```powershell
.\.dotnet\dotnet.exe restore WhisperDesk.sln --property:Platform=x64
.\.dotnet\dotnet.exe build WhisperDesk.sln --configuration Release --no-restore --property:Platform=x64 --verbosity:minimal
.\.dotnet\dotnet.exe test WhisperDesk.sln --configuration Release --no-build --no-restore --property:Platform=x64 --verbosity:minimal
```

New tests worth having (all hardware-free):

- round-trip `Theme` through `JsonSettingsStore`, including a settings file that predates the key;
- the theme-name → dictionary-path resolver, including an unknown value falling back to `System`;
- a resource test asserting both dictionaries define the same key set, so a key added to one and
  forgotten in the other fails the build rather than throwing at runtime.

Manual rows for `docs/manual-test-plan.md` (they cannot be automated, and must not be
reported as passed unless actually run). These were written on 2026-12-01 as rows **R1-R5** under
that document's new "Theme and appearance" section, and all five are **NOT RUN**:

- start in each of the three theme settings; confirm no flash of the wrong theme at startup;
- switch themes with a transcript open and with a recording in progress — the switch must not
  interrupt capture;
- change the Windows app theme while WhisperDesk is running on `System`;
- high-DPI and 125 %/150 % scaling on both themes;
- the two states that are hard to see: Recovered chip and an in-progress download.

Rows R1-R5 widen each of those five lines into the gate's own format, adding the checks the stage
list leaves implicit: R2 verifies with `scriptserify-recording.ps1` that a theme switch during
capture does not interrupt it, and R4 exercises the minimum window width at each scale, because the
transcript pane is only about 570 px wide there and the toolbar must wrap rather than clip.

A WPF startup/shutdown smoke test is required before commit, since the resource dictionaries are
loaded at startup — a missing key is a runtime `XamlParseException`, not a build error.

## Risks

- **`StaticResource` → `DynamicResource` is the whole job's hinge.** Missing one leaves a stale
  colour after a switch; those are easy to miss in rarely-visited states (error banner, recovery
  notice, empty transcript, download progress).
- The literal colours in `MainWindow.xaml` are mostly *semantic* highlights (search hit `#F2C879`,
  danger text `#FFB3BC`). Name them for their meaning, not their hue, or the dark values will be
  guesswork.
- Contrast: today's mint `#4FD1A5` fails on a light ground at text sizes, which is why the accent
  moved to violet. Any later accent change needs re-checking against both grounds.
- Scope creep: the settings nav is the only structural change sanctioned here. Anything else that
  moves a control belongs in a separate checkpoint.

## Suggested sequencing

Stages 1 and 2 are one commit (the app is visually broken in between). Stage 3 and stage 4 are
separate commits. Stage 5 is independent of 3 and 4 and could land immediately after 2, which has
the advantage of making the rest of the work reviewable in both themes as it goes.
