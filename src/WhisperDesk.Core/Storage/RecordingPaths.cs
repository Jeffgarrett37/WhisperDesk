namespace WhisperDesk.Core.Storage;

public sealed record RecordingPaths(string Id, string DirectoryPath)
{
    public string MicrophoneFile => Path.Combine(DirectoryPath, "mic.wav");

    public string ComputerFile => Path.Combine(DirectoryPath, "computer.wav");

    public string MixFile => Path.Combine(DirectoryPath, "mix.wav");

    public string MetadataFile => Path.Combine(DirectoryPath, "recording.json");
}
