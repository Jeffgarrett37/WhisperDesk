# Troubleshooting

## Windows SmartScreen warns about the installer

The beta installer is not Authenticode-signed, so Windows SmartScreen may show an unrecognized-app warning. After confirming the file came from the official WhisperDesk release, select **More info**, verify the displayed application name, and select **Run anyway**. Signing is planned only after a legitimate certificate is available.

## A selected device is unavailable

Select **Refresh** after reconnecting the device. WhisperDesk does not silently replace a specifically remembered microphone; choose an available endpoint explicitly.

## Specific-application capture is unavailable

Per-process loopback requires Windows 10 build 19041 or later. Refresh the application list and choose a visible top-level application. Some applications split work across processes; WhisperDesk includes the chosen process tree.

## A recording completed with warnings

Open **Settings → Storage & diagnostics → Logs → Open folder** and inspect the newest JSON log (or browse to `%LOCALAPPDATA%\WhisperDesk\Logs`). Source failures are isolated where possible so already-written audio is preserved.

## A recording is labelled "Recovered"

WhisperDesk found a recording that a crash or forced shutdown left unfinalized and repaired it on the next launch: the source WAV headers were corrected and `mix.wav` was regenerated. The recovery note is stored in the recording's metadata. Automatic recovery can be turned off in **Settings → Reliability**.

## Reporting a problem

Open **Settings → Storage & diagnostics** and use **Copy diagnostics** to capture the WhisperDesk version, OS build, architecture, and storage paths. Add the recording mode, selected device names, reproduction steps, and the relevant log excerpt. Do not share a private recording or transcript unless you intentionally want it disclosed.
