# Privacy

WhisperDesk is local by default:

- Recordings remain under `%LOCALAPPDATA%\WhisperDesk\Recordings`.
- Transcripts remain beside their recording metadata.
- Whisper inference runs on this computer after recording is complete.
- Models are stored under `%LOCALAPPDATA%\WhisperDesk\Models` and are downloaded only when requested.
- Speaker-diarization models are stored under `%LOCALAPPDATA%\WhisperDesk\Models\speaker` and are downloaded only when requested; speaker identification (clustering) runs entirely on this computer after Whisper transcription, never during capture, and no audio or transcript text leaves the machine for it.
- The universal library search index (recording tags plus transcript text) lives only in process memory. It is rebuilt by re-reading each recording's `transcript.json` and is never written to disk; related log lines carry recording ids and match counts only, never tag names or transcript text.
- Optional CUDA runtime files are stored under `%LOCALAPPDATA%\WhisperDesk\Runtimes`.
- Update installers are staged under `%LOCALAPPDATA%\WhisperDesk\Updates`.
- No WhisperDesk server, account, telemetry, or analytics service exists.
- Recording audio and transcript text are never uploaded by WhisperDesk.

## Network destinations

WhisperDesk makes no background network request by default. Network access occurs only after an
explicit user action, except that a user may separately opt in to update checks at startup.

| Destination | Purpose | When used |
| --- | --- | --- |
| `huggingface.co` | Download a selected Whisper model from the upstream whisper.cpp mirror, or the pinned-commit pyannote speaker-segmentation model. | The user selects **Download** for a model, or **Download speaker models**. |
| `github.com` (release assets) | Download the pinned 3D-Speaker embedding model from the `k2-fsa/sherpa-onnx` release assets. | The user selects **Download speaker models**. |
| `api.nuget.org` | Download the optional, version-pinned CUDA 13 native runtime pack. | The user selects **Download pack**. |
| `api.github.com` | List private-repository releases and download a selected release's installer and checksum manifest. | The user selects **Check for updates** / **Download and install**, or explicitly enables startup checks. |

The GitHub personal access token is DPAPI-encrypted for the current Windows user in
`%LOCALAPPDATA%\WhisperDesk\update-token.bin`. It is not stored in `settings.json`, logs, or
**Copy diagnostics** output. It leaves the machine only in the HTTPS `Authorization` header sent
to `api.github.com`; WhisperDesk does not send it to redirected asset hosts.

Local structured logs contain technical events and device/process identifiers, never audio
contents, transcript text, or update credentials.
