namespace WhisperDesk.Tests;

internal static class RepositoryPaths
{
    public static string Root
    {
        get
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
}
