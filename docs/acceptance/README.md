# Acceptance records

This directory holds the committed, human-reviewed record for each release gate. It contains text and measurements only.

The active consolidated gate is `0.5.1-beta.1.md`, which supersedes the unrun `0.5.0-beta.1.md`
(the multi-channel capture fold-down is a strict addition to checkpoint 10's scope, which was itself
a strict addition to checkpoints 7, 8, 8b, and 9's). The unrun `0.1.0-beta.1.md`, `0.2.0-beta.1.md`,
`0.3.0-beta.1.md`, `0.4.0-beta.1.md`, and `0.5.0-beta.1.md` records are retained as superseded
history; none of their results may be inferred or copied forward as passed.

1. Build, install, or extract the exact artifact under test and record its commit SHA and checksum.
2. Copy `TEMPLATE.md` to a version-specific record.
3. Run `docs/manual-test-plan.md` in order. At every recording checkpoint, run `.\scripts\verify-recording.ps1 -Path "<recording folder>"` and transcribe its measurements.
4. Finish with `.\scripts\collect-acceptance-evidence.ps1`. It writes environment, verifier, filtered error-log, and model-inventory evidence under the gitignored `artifacts/acceptance/` tree.
5. Review the evidence and copy relevant numbers into the record by hand. Do not copy WAV files, transcript text, model bytes, or full logs into Git.
6. Commit the completed record tied to its tested commit. Every blocking row must be `PASS` (or a justified `N/A`) before a release tag is created.

The evidence tree is disposable and untracked. The markdown record is the durable release decision.
