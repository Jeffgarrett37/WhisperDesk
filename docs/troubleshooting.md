# Troubleshooting

## A selected device is unavailable

Select **Refresh** after reconnecting the device. WhisperDesk does not silently replace a specifically remembered microphone; choose an available endpoint explicitly.

## Specific-application capture is unavailable

Per-process loopback requires Windows 10 build 19041 or later. Refresh the application list and choose a visible top-level application. Some applications split work across processes; WhisperDesk includes the chosen process tree.

## A recording completed with warnings

Open `%LOCALAPPDATA%\WhisperDesk\Logs` and inspect the newest JSON log. Source failures are isolated where possible so already-written audio is preserved.

## Reporting a problem

Include the WhisperDesk version, Windows build, recording mode, selected device names, reproduction steps, and relevant log excerpt. Do not share a private recording or transcript unless you intentionally want it disclosed.
