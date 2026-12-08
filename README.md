# WhisperDesk

WhisperDesk is a native Windows desktop application for recording microphone and computer audio and transcribing it locally after the recording is complete.

It follows a record-first workflow: capture reliable, source-separated audio first, then optionally run local Whisper transcription. There is no account, cloud upload, live transcription, telemetry, or analytics.

## Features

- Select a microphone, all audio from a Windows output endpoint, or one visible application's process tree.
- Record microphone and computer audio together on one real-world timeline.
- Preserve `mic.wav`, `computer.wav`, and a conservative `mix.wav` playback file.
- Browse, tag, search (by recording name or transcript text, with match snippets), and sort (newest/oldest) completed recordings in the library sidebar, with a per-recording transcription-status label and any-of tag filter chips.
- Rename a recording, or delete it after a confirmation prompt.
- Import WAV, MP3, MP4, M4A, MOV, AAC, WMA, or FLAC media into the managed recording library; video imports extract audio only.
- Play completed recordings, click a transcript timestamp to seek playback.
- Run local post-recording transcription with separately labeled `You` and `Computer` segments; an optional, explicitly downloaded silence-detection model gates transcription to detected speech and a built-in cleanup pass removes hallucinated stubs, duplicates, repetition loops, and silence-window phrases.
- Use bundled Vulkan acceleration (with CPU fallback), or optionally install the local CUDA 13 runtime pack.
- Manage the expanded Whisper model catalog with download sizes, installed state, recommendations, Turbo, and curated quantized variants.
- Check and install authenticated private-repository releases from inside Settings; startup checks are opt-in and off by default.
- Read a transcript in its own full-height **Transcript** tab (`Ctrl+T`) with a centred reading column, colour-coded speakers, adjustable font size, and optional timestamps; review, search, edit, save, copy (with or without timestamps), and export transcripts (Text, Markdown, SRT, VTT, JSON).
- Close the window to the notification area while a recording keeps running; restore it or **Quit** from the tray microphone icon (or run `WhisperDesk.App.exe --quit`).
- Automatically recover recordings interrupted by a crash on the next launch.
- Configure defaults, optional auto-transcription, and view storage paths and diagnostics from an in-app **Settings** screen.

## Keyboard shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+R` | Start recording |
| `Ctrl+S` | Stop recording |
| `Ctrl+P` | Play / pause playback |
| `Ctrl+N` | New recording |
| `Ctrl+I` | Import audio or video |
| `Ctrl+T` | Open the Transcript tab |
| `F1` | Open settings |

## Screenshots

<!-- Add verified screenshots from a release build before the stable release. -->

## Installation

The current release is `0.6.0-beta.1`, published as a prerelease on this private repository's Releases page. Choose one of these self-contained x64 assets:

- `WhisperDesk-Setup-0.6.0-beta.1.exe` — per-user installer with a Start Menu shortcut and optional desktop shortcut. It requires no administrator elevation.
- `WhisperDesk-0.6.0-beta.1-win-x64-portable.zip` — extract the entire folder and run `WhisperDesk.App.exe`; no separate .NET runtime is required.

The beta is unsigned and may show a Windows SmartScreen warning. Uninstalling the application deliberately preserves recordings, transcripts, downloaded models, settings, and logs under `%LOCALAPPDATA%\WhisperDesk`.

## Quick Start

1. Open WhisperDesk.
2. Choose a microphone, or select **None**.
3. Choose **None**, **All system audio**, or **Specific application** for computer audio.
4. Select **Record**, then **Stop** when finished.
5. Play the mixed recording from the completed-recording view, or select an earlier one from the sidebar's taggable recording library, searchable by name or transcript text and sortable.
6. Rename or delete a recording from the completed-recording view, or import a supported audio/video file with **Import audio or video…**.
7. Download/select a local model and select **Transcribe**.
8. Search the transcript, click a timestamp to seek playback, edit segment text and **Save edits**, or **Copy**/**Export** the transcript.
9. Open **Settings** (sidebar footer or `F1`) to set defaults, choose acceleration, manage models, configure authenticated updates, reach storage folders, or copy diagnostics.

If WhisperDesk is force-closed mid-recording, the next launch repairs the interrupted recording and shows it in the library marked **Recovered**.

## Recording Modes

- **Microphone only** records the selected active capture endpoint.
- **All system audio** captures the selected Windows render endpoint through WASAPI loopback.
- **Specific application** captures the selected process tree through Windows per-process WASAPI loopback.
- Microphone and computer sources can be recorded simultaneously and remain independently addressable.

## Transcription

Whisper transcription is post-recording only. WhisperDesk never loads a model while recording. Microphone and computer tracks are transcribed independently, then segments are merged by their shared recording timestamps without destroying overlaps.

## Models

Models are not bundled with the application or installer. They are downloaded only after an explicit user action and stored under `%LOCALAPPDATA%\WhisperDesk\Models`.

## Privacy

Recordings and transcripts remain on this computer. Whisper inference is local. No WhisperDesk server, account, telemetry, or analytics service exists. Network access is opt-in for model/runtime downloads and authenticated private-repository updates. See [privacy.md](docs/privacy.md).

## System Requirements

- Windows 10 build 19041 or later, or Windows 11
- x64 processor and operating system
- A working Windows audio endpoint for recording features
- .NET 10 SDK only when building from source; release builds are self-contained

## Where Files Are Stored

Application data lives under `%LOCALAPPDATA%\WhisperDesk`:

- `Recordings` — source audio, mix, metadata, and transcripts
- `Models` — user-downloaded Whisper models
- `Logs` — local diagnostic logs
- `Runtimes` — optional downloaded acceleration packs
- `Updates` — verified installers staged by the in-app updater

## Troubleshooting

See [troubleshooting.md](docs/troubleshooting.md). Do not share recordings or transcripts with a bug report unless you intentionally want others to access that content.

## Development

The codebase targets `net10.0-windows10.0.19041.0`, x64, WPF, MVVM, NAudio 3.1.0, and Whisper.net 1.9.1. Architecture details are in [architecture.md](docs/architecture.md).

## Building From Source

```powershell
.\.dotnet\dotnet.exe restore WhisperDesk.sln --property:Platform=x64
.\.dotnet\dotnet.exe build WhisperDesk.sln --configuration Release --property:Platform=x64
.\.dotnet\dotnet.exe test WhisperDesk.sln --configuration Release --no-build --property:Platform=x64
```

Run from source with:

```powershell
.\.dotnet\dotnet.exe run --project .\src\WhisperDesk.App\WhisperDesk.App.csproj --configuration Release --property:Platform=x64
```

Visual Studio with the .NET 10 desktop workload can also open `WhisperDesk.sln`; select x64 and make `WhisperDesk.App` the startup project.

## Releases

Published releases appear on this private repository's GitHub **Releases** page with a per-user Windows installer, a self-contained portable ZIP, and SHA256 checksums. Releases remain prereleases until the hardware and manual acceptance gate passes; the gate and its committed records live under [docs/acceptance](docs/acceptance/README.md). Release preparation and tag rules are documented in [releasing.md](docs/releasing.md).

## Versioning

WhisperDesk uses Semantic Versioning. `Directory.Build.props` is the canonical version source, and release tags use `v<version>`.

## Roadmap

Potential future work includes multi-speaker diarization, video-file transcription, meeting detection, tray controls, pause/resume, global shortcuts, code signing, translation, word-level timestamps, and a waveform editor.

## License

WhisperDesk is released under the [MIT License](LICENSE). Third-party components and the optional downloadable models keep their own licenses, listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt); both files ship beside the executable and in the installer.
