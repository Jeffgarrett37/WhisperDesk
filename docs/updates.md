# In-app Updates

WhisperDesk updates from this repository's private GitHub Releases feed. No update request is made
until the user saves a token and selects **Check for updates**, unless the user explicitly enables
the off-by-default **Check for updates on startup** setting.

## Private-repository token

Use a fine-grained GitHub personal access token with read access only to the private WhisperDesk
repository. WhisperDesk protects it with Windows DPAPI for the current user and writes only the
encrypted bytes to `%LOCALAPPDATA%\WhisperDesk\update-token.bin`. The token is never written to
`settings.json`, logs, transcripts, recording metadata, or **Copy diagnostics** output.

For an update operation, the token is sent only as a bearer credential over HTTPS to
`api.github.com`. It is used to list `/repos/Jeffgarrett37/WhisperDesk/releases` and request the
private release assets. Every release is currently a prerelease, so enable **Include prerelease
updates** to receive beta builds.

## Selection and verification

Release tags are parsed and sorted using Semantic Versioning 2.0.0 precedence, including numeric
prerelease identifiers. Drafts, malformed tags, releases excluded by the prerelease setting, and
releases without both required assets are ignored.

WhisperDesk downloads `SHA256SUMS.txt` and the matching
`WhisperDesk-Setup-<version>.exe` through GitHub's authenticated asset API. The installer streams to
`%LOCALAPPDATA%\WhisperDesk\Updates\<version>\Setup.exe.part`. Its SHA-256 must match the manifest
before the file is atomically renamed to `Setup.exe`; a mismatch aborts and deletes the payload.
The hash is checked again immediately before launch.

## Installer handoff

After verification, WhisperDesk starts the installer with `/SILENT /NORESTART` and shuts itself
down so the application files can be replaced. The Inno Setup definition uses the same
`WhisperDesk.SingleInstance.v1` mutex as the application. The per-user installer does not elevate,
and uninstall/upgrade preserves `%LOCALAPPDATA%\WhisperDesk` user data.

The complete authenticated check, download, hash verification, silent installation, and user-data
survival flow remains a blocking human acceptance test until it is performed against a real
private release.
