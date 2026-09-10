using System.Diagnostics.CodeAnalysis;

namespace WhisperDesk.Transcription.Models;

[SuppressMessage(
    "Naming",
    "CA1707:Identifiers should not contain underscores",
    Justification = "The quantized catalog keys mirror the upstream Whisper.net QuantizationType names (Q5_0, Q4_0, …); these enum names are persisted verbatim in settings.json, so renaming them would break existing user configurations.")]
public enum TranscriptionModel
{
    TinyEn,
    BaseEn,
    SmallEn,
    MediumEn,
    LargeV3,
    LargeV3Turbo,
    LargeV3TurboQ5_0,
    LargeV3Q5_0,
    MediumEnQ5_0,
}
