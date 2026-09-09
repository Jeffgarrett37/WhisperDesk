# Privacy

WhisperDesk is local by default:

- Recordings remain under `%LOCALAPPDATA%\WhisperDesk\Recordings`.
- Transcripts remain beside their recording metadata.
- Whisper inference runs on this computer after recording is complete.
- Models are stored under `%LOCALAPPDATA%\WhisperDesk\Models` and are downloaded only when requested.
- No WhisperDesk server, account, telemetry, or analytics service exists.
- Recording audio is not uploaded by WhisperDesk.

Network access in the first release is intended primarily for explicit model downloads. Logs contain technical events and device/process identifiers, never audio contents or transcript text.
