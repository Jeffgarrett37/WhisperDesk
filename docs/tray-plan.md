# Close to the system tray — implementation plan

Status: implemented 2026-12-08 as written (see the "Close to the system tray" section of
`PROJECT_STATUS.md` for what landed, its small deviations, and the NOT RUN manual rows D3-D5). The
decisions below are owner-settled and must not be re-opened.

## What the owner asked for

1. Closing the window (title-bar X, Alt+F4, taskbar "Close window") **always** hides WhisperDesk to the
   notification area instead of exiting, whether or not a recording is running. The window leaves the
   taskbar. A running recording keeps recording.
2. **No notification / balloon / toast** when it hides. Ever.
3. The tray icon is a **microphone glyph**, never a red "recording" dot, and it never changes to one.
4. The icon must be allowed to sit in the taskbar **overflow** (the `^` flyout). Windows 11 already puts a
   new icon there; do nothing that promotes it.
5. **Quit** in the tray menu is the only way (besides the paths below) to exit, and it uses the existing
   controlled shutdown, so a running recording is stopped and finalised exactly as closing the window
   does today. No confirmation dialog.
6. Install stays **per-user, no elevation**. No installer privilege change, no machine-wide registration.

## Settled design

### Tray icon: WinForms `NotifyIcon`, no new package

- Add `<UseWindowsForms>true</UseWindowsForms>` to `src/WhisperDesk.App/WhisperDesk.App.csproj`. This is
  part of the `Microsoft.WindowsDesktop.App` framework the app already ships self-contained, so there is
  no new package, no `Directory.Packages.props` change and no `THIRD-PARTY-NOTICES.txt` change.
- **Gotcha:** `ImplicitUsings` is on (`Directory.Build.props`), and `UseWindowsForms` adds a global
  `using System.Windows.Forms;`, making `Application`, `MessageBox`, `Button`, `Clipboard`, `KeyEventArgs`
  etc. ambiguous across the whole App project (and the test project, which references it if it also gets
  WinForms — it should not need to). Remove it in the App csproj:
  `<ItemGroup><Using Remove="System.Windows.Forms" /><Using Remove="System.Drawing" /></ItemGroup>`
  and fully qualify WinForms/System.Drawing types only inside the tray files.
- Rely on `NotifyIcon`'s built-in `TaskbarCreated` handling for Explorer restarts. Do not set
  `BalloonTip*` and never call `ShowBalloonTip`.
- `NotifyIcon` events arrive on the WPF UI thread (its message window is pumped by the WPF dispatcher).

### New files (all under `src/WhisperDesk.App/`)

- `Services/IAppLifetime.cs` + `Services/AppLifetime.cs` — the single owner of "the app is really
  exiting":
  - `bool IsExitRequested { get; }`
  - `void MarkExiting()` — sets the flag only (used by the updater and Windows session end, which close
    the window themselves).
  - `void RequestExit()` — sets the flag, then on the dispatcher calls `Application.Current.MainWindow?.Close()`
    so the window's existing `OnClosing` controlled-shutdown path runs (this works on a hidden window).
  - Registered as a singleton in `App.xaml.cs`.
- `Services/ITrayIconService.cs` + `Services/TrayIconService.cs` (`IDisposable`) — owns the
  `NotifyIcon`:
  - Created and made visible once at startup, after the main window is shown, and kept for the whole
    session (it is visible while the window is visible too — simplest and matches "it lives in the tray").
  - Text (tooltip): `WhisperDesk`. Do not put recording state in the icon; tooltip may say
    `WhisperDesk – recording` while `CurrentState` is Preparing/Recording/Stopping if that is trivially
    available from `MainWindowViewModel` (optional; keep ≤ 63 chars).
  - Context menu (`ContextMenuStrip`): **Open WhisperDesk** (bold, default) and **Quit WhisperDesk**.
    Left double-click (and single left click) = Open.
  - Open → `ShowMainWindow()` (below). Quit → `IAppLifetime.RequestExit()`.
  - Disposed in `App.OnExit` **before** the host is disposed, setting `Visible = false` first, so no
    ghost icon is left behind.
  - Re-renders its icon on `SystemEvents.UserPreferenceChanged` (category `General`), the same pattern
    `Services/ThemeService.cs` already uses (that event is raised on another thread; marshal to the UI
    dispatcher; unsubscribe on dispose).
- `Services/TrayIconRenderer.cs` — pure, testable: `static System.Drawing.Icon Render(int sizePx, bool lightTaskbar)`.
  - Draw the microphone glyph `U+E720` from font family `Segoe Fluent Icons`, falling back to
    `Segoe MDL2 Assets`, falling back to a simple drawn capsule-plus-stand geometry if neither font
    exists (CI runners may lack the Fluent font). Render with WPF (`DrawingVisual` + `FormattedText` /
    `RenderTargetBitmap`, Pbgra32), centred, about 80 % of the square, transparent background.
  - Colour: near-black (`#1F1F1F`) when the taskbar is light, white when it is dark. Taskbar lightness =
    `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize` DWORD `SystemUsesLightTheme`
    (1 = light; missing/unreadable = dark). Note this is **SystemUsesLightTheme**, not the
    `AppsUseLightTheme` value `ThemeService` reads.
  - Convert to `System.Drawing.Icon` by building a 32bpp ARGB `System.Drawing.Bitmap` from the pixels,
    `GetHicon()`, `Icon.FromHandle(h)`, then **clone** the icon and `DestroyIcon(h)` (P/Invoke
    `user32!DestroyIcon`) so no GDI handle leaks on each re-render. Dispose the previous icon after the
    `NotifyIcon.Icon` swap.
  - Size: `System.Windows.Forms.SystemInformation.SmallIconSize.Width` (the process is PerMonitorV2, so
    this is the primary monitor's scaled small-icon size).
  - Not a committed binary: nothing new goes into `Assets/`, so the AGENTS.md committed-binary rule is
    untouched.

### Changed files

- `Views/MainWindow.xaml.cs` — `OnClosing`:
  1. Keep the existing `if (closeApproved) return;` as the **first** line (`TranscriptScrollTests`
     sets `closeApproved` by reflection and relies on it).
  2. If `!appLifetime.IsExitRequested`: `e.Cancel = true;` remember the current restore bounds and
     maximized flag (see below), call `Hide()`, notify the view model (`viewModel.SetHiddenToTray(true)`),
     and return. Nothing else: no notification.
  3. Otherwise run today's controlled shutdown unchanged, but use the remembered bounds if the window is
     hidden (`!IsVisible`) so placement saved at quit is the last visible placement.
  - Add `public void ShowFromTray()` (presentation only): `Show()`; if `WindowState == Minimized` set
    `Normal`; `Activate()`; `Topmost = true; Topmost = false;` (same trick `App.StartActivationListener`
    uses); `viewModel.SetHiddenToTray(false)`.
  - `MainWindow`'s constructor gains `IAppLifetime` (DI builds it). Update `TranscriptScrollTests`'
    `new MainWindow(...)` call accordingly (pass a new `AppLifetime()`); its reflection-based
    `closeApproved` close keeps working.
  - Minimise is unchanged: minimise still goes to the taskbar.
- `App.xaml.cs`:
  - Register `IAppLifetime` and `ITrayIconService`; after `window.Show()` create/show the tray icon.
  - `StartActivationListener`: the "second launch surfaces the first" path must call
    `MainWindow.ShowFromTray()` (a hidden window must come back when the user launches WhisperDesk again
    from Start), not only un-minimise.
  - Handle `SessionEnding` (sign-out / shutdown / Restart Manager during an installer run):
    `appLifetime.MarkExiting()` so Windows' own close of the window takes the controlled-shutdown path
    instead of hiding. Do not cancel the session end.
  - `--quit` command-line switch (needed so a hidden instance can be exited without the GUI — by the
    validation smoke test, and by scripts): in `OnStartup`, before anything else except `RuntimeProbe`,
    if the args contain `--quit` (case-insensitive): if another instance owns the mutex, set a second
    named auto-reset event `WhisperDesk.Quit.v1`, then `Shutdown()` this process; if no other instance
    exists, just `Shutdown()` without starting anything. The first instance's listener thread waits on
    both events (`WaitHandle.WaitAny`) and, on the quit event, dispatches `appLifetime.RequestExit()`.
    Put the argument parsing in a tiny pure helper (e.g. `CommandLine.IsQuit(string[] args)`) so it is
    unit-testable. Keep the listener's existing shutdown/`ObjectDisposedException` handling.
  - `OnExit`: dispose the tray service first (see above).
- `ViewModels/MainWindowViewModel.cs`:
  - Add `IsHiddenToTray` (observable bool) and `SetHiddenToTray(bool)`.
  - **Idle meters must stop while hidden** (otherwise the microphone stays open and Windows' mic-in-use
    indicator stays lit with no window): `RefreshInputMonitor()` passes
    `WindowState == WindowState.Minimized || IsHiddenToTray` as the "window away" argument to
    `InputMonitorPolicy.Decide`; call `RefreshInputMonitor()` from `OnIsHiddenToTrayChanged`. Rename the
    `InputMonitorPolicy.Decide` parameter from `isWindowMinimized` to `isWindowAway` (and its comment in
    `OnWindowStateChanged`) so the meaning stays honest. Do not touch the recording pipeline.
  - The updater path (`Application.Current?.Shutdown()` after `LaunchInstaller`, around line 1358):
    call `appLifetime.MarkExiting()` immediately before `Shutdown()`. Inject `IAppLifetime` into the view
    model via its constructor **as an optional parameter defaulting to a new `AppLifetime()`** if the
    test fixture's constructor calls (`MainWindowViewModelTests.cs` ~lines 1355 and 1417) would otherwise
    all need editing; otherwise add it and update the fixture. Do not change the updater's ordering or
    timing.

## Out of scope (do not do)

- No balloon, toast, flash or sound on hide.
- No "start minimized to tray", no run-at-login, no setting to turn the behaviour off (owner: close
  always goes to the tray).
- No change to capture, writers, mixing, `RecordingService`, or the installer script. Inno's existing
  `AppMutex` already makes Setup/uninstall ask the user to close WhisperDesk; with this change the user
  answers that by choosing **Quit** in the tray. Record that in docs; do not change the `.iss`.

## Tests (hardware-free, must pass on the GitHub `windows-latest` runner)

- `InputMonitorPolicyTests`: existing minimised cases still hold under the renamed parameter; add that
  "away" (hidden) returns no target.
- `MainWindowViewModelTests`: with a selected microphone on the setup screen, `SetHiddenToTray(true)`
  makes the fake input monitor's target null, and `SetHiddenToTray(false)` restores it.
- `TrayIconRendererTests`: renders at 16, 20, 24, 32 px for both taskbar modes without throwing; the icon
  has the requested size; some pixels are opaque and the corners are transparent; light-taskbar pixels
  are dark and dark-taskbar pixels are light. Must not depend on a specific font being installed. Run on
  an STA thread if WPF rendering needs it (follow how existing WPF-rendering tests in
  `tests/WhisperDesk.Tests` do it).
- `AppLifetimeTests`: `MarkExiting` sets the flag without touching any window; flag starts false.
- `CommandLineTests`: `--quit`, `--QUIT`, `/quit` (decide: accept `--quit` case-insensitively only, and
  test that `/quit` and unrelated args are false).
- Do **not** add a test that makes a `NotifyIcon` visible (CI runners have no reliable shell tray).

## Validation (the implementing agent runs all of this and reports truthfully)

From the repo root, using the repo-local SDK:

```powershell
.\.dotnet\dotnet.exe restore WhisperDesk.sln --property:Platform=x64
.\.dotnet\dotnet.exe build WhisperDesk.sln --configuration Release --no-restore --property:Platform=x64 --verbosity:minimal
.\.dotnet\dotnet.exe test WhisperDesk.sln --configuration Release --no-build --no-restore --property:Platform=x64 --verbosity:minimal
git diff --check
```

Zero warnings, all tests pass. `CaptureSourceSwitchTests` is known to be timing-flaky on slow machines
(it fails intermittently on CI with "the gap was not silent" / mixer-count asserts); if only that class
fails, re-run it and report both runs — do not edit it.

Smoke test (the procedure changes with this feature — `CloseMainWindow()` now hides instead of exiting):

1. Launch `src\WhisperDesk.App\bin\x64\Release\net10.0-windows10.0.19041.0\WhisperDesk.App.exe`; poll
   until `MainWindowTitle` is `WhisperDesk`.
2. `CloseMainWindow()`; wait ~3 s; confirm the process is **still running** and has no visible main
   window (`MainWindowHandle` is 0 / `MainWindowTitle` empty after `Refresh()`).
3. Launch the same exe again with no args; confirm the first process's window is visible again (title
   back) and the second process exited.
4. Run the exe with `--quit`; confirm the original process exits within 15 s with exit code 0.
5. Confirm today's `%LOCALAPPDATA%\WhisperDesk\Logs\whisperdesk-*.jsonl` lines from the run have no
   Error/Fatal entries.

Do not commit. Report: files changed, test count before/after, the smoke-test results step by step, and
anything not verified. Not verifiable here and must be reported as NOT RUN: the icon's look in the real
tray at real DPI, the overflow placement, recording continuing for minutes while hidden on real
hardware, sign-out while recording, and an installer upgrade while the app sits in the tray.

## Docs the implementing agent updates

- `docs/manual-test-plan.md`, section "Desktop behavior and packaging": new rows **D3 — Close hides to
  the tray and recording continues [BLOCKING]** (close mid-recording, wait several minutes, reopen from
  the tray, stop, verify duration and audio; no notification appeared; mic-in-use indicator only while
  recording), **D4 — Tray icon and menu [BLOCKING]** (mic glyph readable on light and dark taskbars at
  100/150 %, sits in the overflow, Open/double-click restore, relaunch from Start restores a hidden
  window, Quit mid-recording finalises the recording), **D5 — Sign-out and installer with the app in the
  tray [BLOCKING]** (sign out while recording → recording recovered or finalised; run Setup while hidden
  → Setup asks to close, Quit from tray, upgrade completes). Each `NOT RUN`.
- `docs/architecture.md` line ~27 ("Closing the application while recording invokes this same controlled
  stop path"): now "Quitting (tray **Quit**, `--quit`, Windows sign-out, or the updater) …; closing the
  window only hides it to the tray."
- `AGENTS.md` "Required validation": replace the smoke-test sentence with the new hide → relaunch →
  `--quit` procedure in short form.
- `PROJECT_STATUS.md`: new section "Close to the system tray (2026-12-08)" with what landed, tests, and
  the NOT RUN list; update the "What currently works" Shell bullet and the build/test commands block if
  needed.
- `CHANGELOG.md`: an Unreleased entry.
- `README.md` feature list: one line.
