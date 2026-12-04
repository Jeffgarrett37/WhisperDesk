namespace WhisperDesk.Core.Models;

public static class AudioDevicePairing
{
    /// <summary>
    /// The output endpoint that belongs to the same physical device as <paramref name="microphone"/>
    /// (a headset's speakers for its microphone), matched by Windows container id. Returns
    /// <see langword="null"/> when either container id is unknown or no output shares it.
    /// </summary>
    public static AudioDeviceInfo? FindPairedOutput(AudioDeviceInfo microphone, IEnumerable<AudioDeviceInfo> outputs)
    {
        ArgumentNullException.ThrowIfNull(microphone);
        ArgumentNullException.ThrowIfNull(outputs);
        if (string.IsNullOrEmpty(microphone.ContainerId))
        {
            return null;
        }

        return outputs.FirstOrDefault(output =>
            output.IsAvailable &&
            !output.IsNone &&
            output.Id is not null &&
            string.Equals(output.ContainerId, microphone.ContainerId, StringComparison.OrdinalIgnoreCase));
    }
}
