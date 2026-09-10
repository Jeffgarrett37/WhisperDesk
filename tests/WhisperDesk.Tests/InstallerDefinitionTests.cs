namespace WhisperDesk.Tests;

public sealed class InstallerDefinitionTests
{
    [Fact]
    public void Installer_IsPerUserAndWritesOnlyToTheApplicationDirectory()
    {
        var content = File.ReadAllText(GetInstallerPath());

        Assert.Contains("PrivilegesRequired=lowest", content, StringComparison.Ordinal);
        Assert.Contains(@"DefaultDirName={autopf}\WhisperDesk", content, StringComparison.Ordinal);
        Assert.Contains(@"DestDir: ""{app}""", content, StringComparison.Ordinal);
    }

    [Fact]
    public void Installer_HasNoActiveUserDataCleanupEntries()
    {
        var lines = File.ReadAllLines(GetInstallerPath());
        var activeLines = lines
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith(';'))
            .ToArray();

        Assert.Empty(GetSectionEntries(activeLines, "UninstallDelete"));
        Assert.DoesNotContain(activeLines, line =>
            line.Contains("{localappdata}", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("{userappdata}", StringComparison.OrdinalIgnoreCase) ||
            line.Contains(@"%LOCALAPPDATA%\WhisperDesk", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Installer_UsesTheApplicationSingleInstanceMutexForUpgrades()
    {
        var content = File.ReadAllText(GetInstallerPath());

        Assert.Contains("AppMutex=WhisperDesk.SingleInstance.v1", content, StringComparison.Ordinal);
    }

    private static string GetInstallerPath() =>
        Path.Combine(FindRepositoryRoot(), "installer", "WhisperDesk.iss");

    private static IEnumerable<string> GetSectionEntries(string[] lines, string sectionName)
    {
        var sectionHeader = $"[{sectionName}]";
        var start = -1;
        for (var index = 0; index < lines.Length; index++)
        {
            if (string.Equals(lines[index], sectionHeader, StringComparison.OrdinalIgnoreCase))
            {
                start = index + 1;
                break;
            }
        }

        if (start < 0)
        {
            return [];
        }

        return lines.Skip(start).TakeWhile(line => !line.StartsWith('['));
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Directory.Build.props")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException(
            $"Could not find the repository root above '{AppContext.BaseDirectory}'.");
    }
}
