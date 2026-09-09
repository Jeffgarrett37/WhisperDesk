# Releasing

`Directory.Build.props` is the only canonical application-version source. Git tags use `v<version>` and must match the MSBuild `Version` value exactly.

The first release is `0.1.0-beta.1` until physical Windows audio and transcription acceptance tests are complete. Production packaging and GitHub release automation are added in later checkpoints.

Initial binaries and installers are unsigned. Windows SmartScreen warnings may occur until a legitimate Authenticode certificate is configured. Certificates and private keys must never be committed.
