using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace WhisperDesk.Tests;

public sealed partial class VersionSourceTests
{
    [Fact]
    public void DirectoryBuildProps_IsTheOnlyApplicationVersionSource()
    {
        var repositoryRoot = FindRepositoryRoot();
        var propsPath = Path.Combine(repositoryRoot, "Directory.Build.props");
        var document = XDocument.Load(propsPath);
        var version = document.Descendants("Version").Single().Value;

        var versionConsumers = EnumerateFiles(repositoryRoot, "installer", "*.iss")
            .Concat(EnumerateFiles(repositoryRoot, "scripts", "*.ps1"))
            .Concat(EnumerateFiles(repositoryRoot, Path.Combine(".github", "workflows"), "*.yml"))
            .Concat(EnumerateFiles(repositoryRoot, Path.Combine(".github", "workflows"), "*.yaml"));

        foreach (var file in versionConsumers)
        {
            Assert.DoesNotContain(version, File.ReadAllText(file), StringComparison.Ordinal);
        }

        var msbuildFiles = new[] { propsPath }
            .Concat(EnumerateBuildDefinitionFiles(repositoryRoot));
        var versionDefinitions = msbuildFiles
            .Where(file => VersionElementRegex().IsMatch(File.ReadAllText(file)))
            .Select(Path.GetFullPath)
            .ToArray();

        Assert.Equal([Path.GetFullPath(propsPath)], versionDefinitions);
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

    private static IEnumerable<string> EnumerateBuildDefinitionFiles(string repositoryRoot)
    {
        var roots = new[] { "src", "tests", "scripts", "installer", ".github" };
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".csproj",
            ".props",
            ".targets",
        };

        return roots
            .Select(root => Path.Combine(repositoryRoot, root))
            .Where(Directory.Exists)
            .SelectMany(root => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            .Where(file => extensions.Contains(Path.GetExtension(file)));
    }

    private static IEnumerable<string> EnumerateFiles(string repositoryRoot, string relativeRoot, string pattern)
    {
        var root = Path.Combine(repositoryRoot, relativeRoot);
        return Directory.Exists(root)
            ? Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            : [];
    }

    [GeneratedRegex(@"<Version(?:\s[^>]*)?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionElementRegex();
}
