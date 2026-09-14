# WhisperDesk beta acceptance record

- Version:
- Commit SHA:
- Artifact type: installer / portable / source build
- Artifact filename:
- Artifact SHA256:
- Operator:
- Gate date:

## Environment

- Windows edition/build:
- Architecture:
- Windows PowerShell version:
- .NET Desktop Runtime present:
- WhisperDesk ProductVersion:
- Hardware (microphone, output endpoint, CPU/RAM):

## Results

Allowed status values: `PASS`, `FAIL`, `NOT RUN`, `N/A`.

| ID | Test | Class | Status | Measured numbers | Notes / evidence path |
|---|---|---|---|---|---|
| A | Microphone only | BLOCKING | NOT RUN | | |
| B | All-system audio | BLOCKING | NOT RUN | | |
| C | Microphone plus all-system audio | BLOCKING | NOT RUN | | |
| D | Specific-process capture | BLOCKING | NOT RUN | | |
| E | Process silence preserves timeline | BLOCKING | NOT RUN | | |
| F | Long synchronization | BLOCKING | NOT RUN | | |
| G | Captured application exits | BLOCKING | NOT RUN | | |
| H | Microphone disconnect | BLOCKING | NOT RUN | | |
| S1 | Controls remain inert during capture | BLOCKING | NOT RUN | | |
| S2 | Second start is rejected | BLOCKING | NOT RUN | | |
| S3 | Render endpoint disconnect | BLOCKING | NOT RUN | | |
| S4 | Kill-mid-recording recovery | BLOCKING | NOT RUN | | |
| S5 | Remembered microphone unavailable | BLOCKING | NOT RUN | | |
| X1 | Automatic GPU backend selection | BLOCKING | NOT RUN | | |
| X2 | Forced CPU fallback | BLOCKING | NOT RUN | | |
| X3 | CUDA pack download/verify/remove | BLOCKING | NOT RUN | | |
| X4 | Vulkan device-index switch | BLOCKING | NOT RUN | | |
| M1 | Model download lifecycle | BLOCKING | NOT RUN | | |
| M2 | Turbo and quantized model downloads | BLOCKING | NOT RUN | | |
| M3 | Speaker model download, hash verification, and removal | BLOCKING | NOT RUN | | |
| T1 | Native inference and source merge | BLOCKING | NOT RUN | | |
| T2 | Cancel during real inference | BLOCKING | NOT RUN | | |
| T3 | Transcript round-trip and exports | BLOCKING | NOT RUN | | |
| T4 | Auto-transcribe after finalization | BLOCKING | NOT RUN | | |
| T5 | Speaker identification on a real two-person import | BLOCKING | NOT RUN | | |
| T6 | Mic + computer recording keeps You and clusters the computer track | BLOCKING | NOT RUN | | |
| T7 | v1 transcript from a pre-0.3 build still loads and gains default speakers | BLOCKING | NOT RUN | | |
| T8 | Cancel during speaker identification returns within seconds | BLOCKING | NOT RUN | | |
| T9 | Transcript tab reading view | BLOCKING | NOT RUN | | |
| I1 | Real MP3 import | BLOCKING | NOT RUN | | |
| U1 | Update token storage/diagnostics exclusion | BLOCKING | NOT RUN | | |
| U2 | End-to-end authenticated update | BLOCKING | NOT RUN | | |
| D1 | Single-instance guard across reboot | BLOCKING | NOT RUN | | |
| D2 | Window placement after monitor disconnect | BLOCKING | NOT RUN | | |
| P1 | Installer lifecycle and user-data survival | BLOCKING | NOT RUN | | |
| P2 | Portable launch without Desktop Runtime | BLOCKING | NOT RUN | | |

## Defects

| ID | Severity | Description | Disposition |
|---|---|---|---|
| | | | |

## Gate verdict

- Verdict: NOT RUN
- Blocking failures:
- Blocking tests not run:
- Operator:
- Date:
- Release/tag authorization: NOT GRANTED
