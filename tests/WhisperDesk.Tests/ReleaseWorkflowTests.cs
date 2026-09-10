namespace WhisperDesk.Tests;

public sealed class ReleaseWorkflowTests
{
    [Fact]
    public void ReleaseWorkflow_GrantsContentsWritePermission()
    {
        var content = File.ReadAllText(GetReleaseWorkflowPath());

        Assert.Contains("permissions:", content, StringComparison.Ordinal);
        Assert.Contains("contents: write", content, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseWorkflow_TriggersOnVersionTagPushes()
    {
        var content = File.ReadAllText(GetReleaseWorkflowPath());
        var triggerSection = GetSection(content, "on:", "permissions:");

        Assert.Contains("push:", triggerSection, StringComparison.Ordinal);
        Assert.Contains("tags: ['v*']", triggerSection, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseWorkflow_DeclaresManualDryRunTrigger()
    {
        var content = File.ReadAllText(GetReleaseWorkflowPath());
        var triggerSection = GetSection(content, "on:", "permissions:");

        Assert.Contains("workflow_dispatch:", triggerSection, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseCreation_IsGuardedByAPushEventAndVersionTagRefCondition()
    {
        var content = File.ReadAllText(GetReleaseWorkflowPath());
        var releaseStep = GetSection(content, "- name: Create GitHub release", null);

        Assert.Contains(
            "if: github.event_name == 'push' && startsWith(github.ref, 'refs/tags/v')",
            releaseStep,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseWorkflow_RunsTestsBeforePackaging()
    {
        var content = File.ReadAllText(GetReleaseWorkflowPath());
        var testStep = GetSection(content, "- name: Test", "- name: Install Inno Setup when needed");
        var testIndex = content.IndexOf("- name: Test", StringComparison.Ordinal);
        var packagingIndex = content.IndexOf("- name: Build distribution artifacts", StringComparison.Ordinal);

        Assert.Contains("dotnet test WhisperDesk.sln", testStep, StringComparison.Ordinal);
        Assert.True(testIndex >= 0 && packagingIndex > testIndex, "The release test step must run before packaging.");
    }

    private static string GetReleaseWorkflowPath() =>
        Path.Combine(FindRepositoryRoot(), ".github", "workflows", "release.yml");

    private static string GetSection(string content, string startMarker, string? endMarker)
    {
        var start = content.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Could not find section marker '{startMarker}'.");

        if (endMarker is null)
        {
            return content[start..];
        }

        var end = content.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        Assert.True(end >= 0, $"Could not find section end marker '{endMarker}'.");
        return content[start..end];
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
