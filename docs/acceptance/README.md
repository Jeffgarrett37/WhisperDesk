# Acceptance records

This directory holds the committed, human-reviewed record for each release gate. It contains text and measurements only.

1. Build, install, or extract the exact artifact under test and record its commit SHA and checksum.
2. Copy `TEMPLATE.md` to a version-specific record.
3. Run `docs/manual-test-plan.md` in order. At every recording checkpoint, run `.\scripts\verify-recording.ps1 -Path "<recording folder>"` and transcribe its measurements.
4. Finish with `.\scripts\collect-acceptance-evidence.ps1`. It writes environment, verifier, filtered error-log, and model-inventory evidence under the gitignored `artifacts/acceptance/` tree.
5. Review the evidence and copy relevant numbers into the record by hand. Do not copy WAV files, transcript text, model bytes, or full logs into Git.
6. Commit the completed record tied to its tested commit. Every blocking row must be `PASS` (or a justified `N/A`) before a release tag is created.

The evidence tree is disposable and untracked. The markdown record is the durable release decision.
