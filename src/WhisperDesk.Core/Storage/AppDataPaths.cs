namespace WhisperDesk.Core.Storage;

public sealed class AppDataPaths
{
    public AppDataPaths(string? rootDirectory = null)
    {
        RootDirectory = rootDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WhisperDesk");
        RecordingsDirectory = Path.Combine(RootDirectory, "Recordings");
        ModelsDirectory = Path.Combine(RootDirectory, "Models");
        LogsDirectory = Path.Combine(RootDirectory, "Logs");
        RuntimesDirectory = Path.Combine(RootDirectory, "Runtimes");
        UpdatesDirectory = Path.Combine(RootDirectory, "Updates");
        UpdateTokenFile = Path.Combine(RootDirectory, "update-token.bin");
        SettingsFile = Path.Combine(RootDirectory, "settings.json");
        VoicesDirectory = Path.Combine(RootDirectory, "Voices");
        VoicesFile = Path.Combine(VoicesDirectory, "voices.json");
    }

    public string RootDirectory { get; }

    public string RecordingsDirectory { get; }

    public string ModelsDirectory { get; }

    public string LogsDirectory { get; }

    /// <summary>Optional in-app acceleration packs (e.g. the CUDA 13 native runtime).</summary>
    public string RuntimesDirectory { get; }

    /// <summary>Downloaded installer payloads staged by the in-app updater.</summary>
    public string UpdatesDirectory { get; }

    /// <summary>DPAPI-protected credential used only for authenticated update requests.</summary>
    public string UpdateTokenFile { get; }

    public string SettingsFile { get; }

    /// <summary>Remembered speaker voice fingerprints (numbers only, never audio).</summary>
    public string VoicesDirectory { get; }

    public string VoicesFile { get; }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(RecordingsDirectory);
        Directory.CreateDirectory(ModelsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
