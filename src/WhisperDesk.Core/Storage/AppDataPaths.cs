namespace WhisperDesk.Core.Storage;

public sealed class AppDataPaths
{
    public AppDataPaths(string? rootDirectory = null)
    {
        RootDirectory = rootDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WhisperDesk");
        RecordingsDirectory = Path.Combine(RootDirectory, "Recordings");
        LogsDirectory = Path.Combine(RootDirectory, "Logs");
        SettingsFile = Path.Combine(RootDirectory, "settings.json");
    }

    public string RootDirectory { get; }

    public string RecordingsDirectory { get; }

    public string LogsDirectory { get; }

    public string SettingsFile { get; }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(RecordingsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
