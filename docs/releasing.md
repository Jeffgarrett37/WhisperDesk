# Releasing

`Directory.Build.props` is the only canonical application-version source. Git tags use `v<version>` and must match the MSBuild `Version` value exactly.

The current release is `0.9.0-beta.1`. The owner waived the consolidated physical-hardware and manual acceptance gate for `0.5.0-beta.1` and authorized `0.5.1-beta.1` (a capture fix for devices wider than stereo), `0.6.0-beta.1` (transcript editing, find/replace, and the speech-region packing speedup) `0.7.0-beta.1` (the UI redesign and close-to-tray) `0.8.0-beta.1` (Test Mic, microphone fallback, tag manager) and `0.9.0-beta.1` (hotkeys, markers, FLAC compression, batch queue, remembered voices) on the same terms, so that gate remains unrun.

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

`.github/workflows/ci.yml` restores, builds the Release x64 solution with warnings treated as errors, runs the hardware-independent tests, and uploads test results. Every run validates the portable ZIP and installer; pushes to `main` and manually dispatched runs upload them as seven-day workflow artifacts, while pull requests skip only the large upload.

`.github/workflows/release.yml` runs the same quality gate and builds the distribution from the exact tagged commit. A pushed `v*` tag that exactly matches the canonical version automatically publishes a GitHub Release with the portable ZIP, `Setup.exe`, and `SHA256SUMS.txt`. Versions containing a prerelease suffix are published as prereleases. A manual workflow dispatch is a dry run: it uploads short-lived workflow artifacts but cannot create a release.

The same published release feeds the in-app updater (anonymous since 0.9.0-beta.1; a saved token is optional). Do not rename or omit
`SHA256SUMS.txt` or `WhisperDesk-Setup-<version>.exe`: the updater selects those exact asset names,
downloads both through the GitHub asset API, and verifies the installer hash before launch.

## Cutting a release

1. Confirm `Directory.Build.props` contains the intended application version.
2. Finalize `CHANGELOG.md`: rename `## [Unreleased]` to `## [<version>] - <YYYY-MM-DD>`, then add a fresh empty `## [Unreleased]` above it. Use the actual release date.
3. Perform [the complete acceptance gate](manual-test-plan.md) and commit its version-specific record under [acceptance/](acceptance/), tied to the exact tested commit and artifacts. The owner may waive this step; `0.5.0-beta.1`, `0.5.1-beta.1`, `0.6.0-beta.1`, `0.7.0-beta.1`, `0.8.0-beta.1`, and `0.9.0-beta.1` were all cut with the gate unrun.
4. Verify the tag locally with `./scripts/verify-release-tag.ps1 v<version>`. The tag must be exactly `v` followed by the canonical version.
5. Create and push only that tag: `git tag v<version>` followed by `git push origin v<version>`.
6. Watch the **Release** workflow through completion.
7. Open the auto-published GitHub Release and verify that the portable ZIP, installer, and `SHA256SUMS.txt` are attached. Recompute the downloaded asset hashes and compare them with the manifest.

When cut, the current beta release will be public and auto-published as a prerelease. Do not use a test `v*` tag: every matching tag push invokes the publishing path. See [CHANGELOG.md](../CHANGELOG.md) for release contents.

Initial binaries and installers are unsigned. Windows SmartScreen warnings may occur until a legitimate Authenticode certificate is configured. Certificates and private keys must never be committed.
