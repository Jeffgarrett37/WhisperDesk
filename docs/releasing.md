# Releasing

`Directory.Build.props` is the only canonical application-version source. Git tags use `v<version>` and must match the MSBuild `Version` value exactly.

The first release remains `0.1.0-beta.1` until physical Windows audio and transcription acceptance tests are complete.

## Build release artifacts

From the repository root on x64 Windows:

```powershell
.\scripts\publish.ps1
.\scripts\build-installer.ps1
```

The publish script reads the version from `Directory.Build.props`, creates a self-contained `win-x64` application under `artifacts\publish\win-x64`, validates the payload and native Whisper loader, and writes `artifacts\dist\WhisperDesk-<version>-win-x64-portable.zip`. It does not trim, create a single-file bundle, enable ReadyToRun, or include a Whisper model.

The installer script always refreshes the publish and portable ZIP first, checks that the application's product version matches the canonical version, converts the release-number portion to four numeric components for the Win32 file-version resource, and compiles `installer\WhisperDesk.iss` into `artifacts\dist\WhisperDesk-Setup-<version>.exe`. For example, `0.1.0-beta.1` becomes `0.1.0.0`; the complete semantic version remains the installer product version and artifact name. Set `ISCC` to an explicit `ISCC.exe` path if automatic Inno Setup discovery is unsuitable. Run `publish.ps1` alone only when an installer is not needed.

The installer is per-user, x64-only, and requests no elevation. Its uninstall removes application files only. It deliberately preserves `%LOCALAPPDATA%\WhisperDesk`, including recordings, transcripts, downloaded models, settings, and logs.

## Continuous integration

`.github/workflows/ci.yml` restores, builds the Release x64 solution with warnings treated as errors, runs the hardware-independent tests, and uploads test results. Every run validates the portable ZIP and installer; pushes to `main` and manually dispatched runs upload them as seven-day workflow artifacts, while pull requests skip only the large upload. CI does not create releases, tags, or permanent release assets.

Initial binaries and installers are unsigned. Windows SmartScreen warnings may occur until a legitimate Authenticode certificate is configured. Certificates and private keys must never be committed.
