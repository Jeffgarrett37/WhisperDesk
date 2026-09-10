using WhisperDesk.Update;

namespace WhisperDesk.Tests;

public sealed class SemanticVersionTests
{
    [Theory]
    [InlineData("0.2.0-beta.1", "0.2.0-beta.2")]
    [InlineData("0.2.0-beta.2", "0.2.0-beta.10")]
    [InlineData("0.2.0-beta.10", "0.2.0")]
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1")]
    [InlineData("1.0.0-alpha.1", "1.0.0-alpha.beta")]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.11")]
    [InlineData("1.0.0-beta.99999999999999999999", "1.0.0-beta.100000000000000000000")]
    [InlineData("1.0.0-rc.1", "1.0.0")]
    public void CompareTo_UsesSemVerPrereleasePrecedence(string lower, string higher)
    {
        Assert.True(SemanticVersion.Parse(lower) < SemanticVersion.Parse(higher));
    }

    [Fact]
    public void Parse_StripsLeadingVAndBuildMetadata()
    {
        var version = SemanticVersion.Parse("v0.2.0-beta.1+449e178");

        Assert.Equal("0.2.0-beta.1", version.ToString());
        Assert.True(version.IsPrerelease);
    }

    [Fact]
    public void AppVersionInfo_KeepsBuildMetadataForDisplayButNotComparison()
    {
        var info = AppVersionInfo.FromString("0.2.0-beta.1+449e178");

        Assert.Equal("0.2.0-beta.1+449e178", info.DisplayVersion);
        Assert.Equal("0.2.0-beta.1", info.Version.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("1.0")]
    [InlineData("01.0.0")]
    [InlineData("1.0.0-beta.01")]
    [InlineData("1.0.0-beta_1")]
    [InlineData("1.0.0+")]
    [InlineData("1.0.0+build+other")]
    public void TryParse_RejectsInvalidVersions(string value)
    {
        Assert.False(SemanticVersion.TryParse(value, out _));
    }
}
