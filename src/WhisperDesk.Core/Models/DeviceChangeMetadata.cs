namespace WhisperDesk.Core.Models;

/// <summary>
/// One change of capture endpoint during a recording, stored in <c>recording.json</c> as an entry of the
/// optional <c>deviceChanges</c> array. The <c>microphone</c> and <c>computerAudio</c> blocks keep the
/// device the recording <em>started</em> with; this list records what happened afterwards.
/// </summary>
/// <param name="Source">Which track changed: <see cref="DeviceChangeSources"/>.</param>
/// <param name="OffsetMs">Milliseconds since capture started, on the shared recording timeline.</param>
/// <param name="DeviceId">The endpoint involved (the new one for a switch, the lost one for a disconnect).</param>
/// <param name="FriendlyName">The endpoint's display name.</param>
/// <param name="Reason">Why: <see cref="DeviceChangeReasons"/>.</param>
public sealed record DeviceChangeMetadata(
    string Source,
    long OffsetMs,
    string? DeviceId,
    string? FriendlyName,
    string Reason);

public static class DeviceChangeSources
{
    public const string Microphone = "microphone";
    public const string ComputerAudio = "computerAudio";

    public static string FromKind(RecordingSourceKind kind) =>
        kind == RecordingSourceKind.Microphone ? Microphone : ComputerAudio;
}

public static class DeviceChangeReasons
{
    /// <summary>The user picked another device.</summary>
    public const string User = "user";

    /// <summary>The endpoint that had dropped came back and capture returned to it automatically.</summary>
    public const string Reconnect = "reconnect";

    /// <summary>The endpoint disappeared; the track is silent until a device is chosen or it returns.</summary>
    public const string Disconnect = "disconnect";
}
