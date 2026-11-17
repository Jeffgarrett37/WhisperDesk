# Troubleshooting

## Windows SmartScreen warns about the installer

The beta installer is not Authenticode-signed, so Windows SmartScreen may show an unrecognized-app warning. After confirming the file came from the official WhisperDesk release, select **More info**, verify the displayed application name, and select **Run anyway**. Signing is planned only after a legitimate certificate is available.

## A selected device is unavailable

Select **Refresh** after reconnecting the device. WhisperDesk does not silently replace a specifically remembered microphone; choose an available endpoint explicitly.

## Specific-application capture is unavailable

Per-process loopback requires Windows 10 build 19041 or later. Refresh the application list and choose a visible top-level application. Some applications split work across processes; WhisperDesk includes the chosen process tree.

## Recording fails with a channel-conversion error

Older builds could not start on a device that reports more than two capture channels (a four-channel laptop microphone array, or a surround output captured through loopback) and showed `No channel conversion from 4 to 2 channels`. Current builds fold such a source down to the stereo working format automatically; the fold-down is noted in the log. If a channel or format error still appears, the log line for that source names its capture format, and the source can be forced to stereo in **Windows Settings -> System -> Sound**: open the device's properties, then under **Format** (or **Advanced -> Default format**) choose a 2-channel, 48000 Hz option.

## A recording completed with warnings

Open **Settings → Storage & diagnostics → Logs → Open folder** and inspect the newest JSON log (or browse to `%LOCALAPPDATA%\WhisperDesk\Logs`). Source failures are isolated where possible so already-written audio is preserved.

## A recording is labelled "Recovered"

WhisperDesk found a recording that a crash or forced shutdown left unfinalized and repaired it on the next launch: the source WAV headers were corrected and `mix.wav` was regenerated. The recovery note is stored in the recording's metadata. Automatic recovery can be turned off in **Settings → Reliability**.

## The expected GPU backend is not detected

Open **Settings → Acceleration** and read the detected-runtime status. Backend changes require a
restart. Vulkan needs a working Vulkan 1.1+ loader and driver; on a two-adapter system, try the
other GPU device index after restarting. CUDA needs both the optional CUDA 13 runtime pack and
CUDA Toolkit 13.0.1+ installed. If the toolkit is missing, WhisperDesk reports that it is using
Vulkan rather than silently claiming CUDA. Select **CPU**, restart, and retry to isolate a GPU
driver/runtime problem. See [acceleration.md](acceleration.md).

## An update check or download fails

Confirm that the saved fine-grained GitHub token has read access to the private WhisperDesk
repository, then save it again and retry. A 401/403 response is shown as a token/access problem.
Enable **Include prerelease updates** for beta releases. If download verification fails,
WhisperDesk deletes the staged installer; retry from **Check for updates** rather than launching a
file from the Updates folder. See [updates.md](updates.md).

## Reporting a problem

Open **Settings → Storage & diagnostics** and use **Copy diagnostics** to capture the WhisperDesk version, OS build, architecture, and storage paths. Add the recording mode, selected device names, reproduction steps, and the relevant log excerpt. Do not share a private recording or transcript unless you intentionally want it disclosed.
