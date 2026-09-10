using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using WhisperDesk.Core.Storage;
using WhisperDesk.Update;

namespace WhisperDesk.Tests;

public sealed class UpdateServiceTests
{
    [Fact]
    public async Task Check_SelectsNewestReleaseUsingSemVerOrdering()
    {
        using var fixture = new Fixture("0.2.0-beta.1");
        fixture.Handler.Enqueue(HttpStatusCode.OK, ReleasesJson("0.2.0-beta.2", "0.2.0-beta.10"));

        var result = await fixture.Service.CheckAsync("secret", includePrereleases: true);

        Assert.NotNull(result.Release);
        Assert.Equal("0.2.0-beta.10", result.Release.Version.ToString());
        var request = Assert.Single(fixture.Handler.Requests);
        Assert.Equal("/repos/Jeffgarrett37/WhisperDesk/releases", request.RequestUri?.AbsolutePath);
        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
        Assert.Equal("secret", request.Headers.Authorization?.Parameter);
        Assert.Contains(request.Headers.Accept, value => value.MediaType == "application/vnd.github+json");
        Assert.Equal("2022-11-28", Assert.Single(request.Headers.GetValues("X-GitHub-Api-Version")));
    }

    [Fact]
    public async Task Check_ExcludesPrereleasesWhenDisabled()
    {
        using var fixture = new Fixture("0.1.0");
        fixture.Handler.Enqueue(HttpStatusCode.OK, ReleasesJson("0.2.0-beta.1"));

        var result = await fixture.Service.CheckAsync("secret", includePrereleases: false);

        Assert.False(result.IsUpdateAvailable);
    }

    [Fact]
    public async Task Check_ReturnsNoUpdateWhenNewestIsNotNewer()
    {
        using var fixture = new Fixture("0.2.0-beta.2");
        fixture.Handler.Enqueue(HttpStatusCode.OK, ReleasesJson("0.1.0", "0.2.0-beta.2"));

        var result = await fixture.Service.CheckAsync("secret", includePrereleases: true);

        Assert.False(result.IsUpdateAvailable);
        Assert.Contains("up to date", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Check_AuthenticationFailureHasFriendlyMessage(HttpStatusCode status)
    {
        using var fixture = new Fixture("0.1.0");
        fixture.Handler.Enqueue(status, "{}");

        var exception = await Assert.ThrowsAsync<UpdateAuthenticationException>(
            () => fixture.Service.CheckAsync("bad-secret", includePrereleases: true));

        Assert.Contains("token", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bad-secret", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Download_SelectsAssetsAndVerifiesSha256BeforeAtomicRename()
    {
        using var fixture = new Fixture("0.1.0");
        var payload = Encoding.UTF8.GetBytes("verified installer bytes");
        var expectedHash = Convert.ToHexStringLower(SHA256.HashData(payload));
        fixture.Handler.Enqueue(HttpStatusCode.OK, $"{expectedHash}  WhisperDesk-Setup-0.2.0-beta.1.exe\n", "text/plain");
        fixture.Handler.EnqueueBytes(payload);

        var installer = await fixture.Service.DownloadAsync(CreateRelease(), "secret");

        Assert.True(File.Exists(installer.Path));
        Assert.Equal(payload, await File.ReadAllBytesAsync(installer.Path));
        Assert.Equal(expectedHash, installer.ExpectedSha256);
        Assert.False(File.Exists(installer.Path + ".part"));
        Assert.Equal(2, fixture.Handler.Requests.Count);
        Assert.All(fixture.Handler.Requests, request =>
            Assert.Contains(request.Headers.Accept, value => value.MediaType == "application/octet-stream"));
    }

    [Fact]
    public async Task Download_HashMismatchAbortsAndDeletesPartialAndFinalFiles()
    {
        using var fixture = new Fixture("0.1.0");
        var expectedHash = new string('a', 64);
        fixture.Handler.Enqueue(HttpStatusCode.OK, $"{expectedHash} *WhisperDesk-Setup-0.2.0-beta.1.exe\n", "text/plain");
        fixture.Handler.EnqueueBytes(Encoding.UTF8.GetBytes("tampered"));

        var exception = await Assert.ThrowsAsync<InvalidDataException>(
            () => fixture.Service.DownloadAsync(CreateRelease(), "secret"));

        Assert.Contains("SHA-256", exception.Message, StringComparison.OrdinalIgnoreCase);
        var updateDirectory = Path.Combine(fixture.Paths.UpdatesDirectory, "0.2.0-beta.1");
        Assert.False(File.Exists(Path.Combine(updateDirectory, "Setup.exe")));
        Assert.False(File.Exists(Path.Combine(updateDirectory, "Setup.exe.part")));
    }

    [Fact]
    public async Task LaunchInstaller_RechecksHashAndDeletesChangedPayloadBeforeLaunch()
    {
        using var fixture = new Fixture("0.1.0");
        var path = Path.Combine(fixture.Paths.UpdatesDirectory, "Setup.exe");
        Directory.CreateDirectory(fixture.Paths.UpdatesDirectory);
        await File.WriteAllTextAsync(path, "changed after download");

        var exception = Assert.Throws<InvalidDataException>(() =>
            fixture.Service.LaunchInstaller(new UpdateInstaller(path, new string('0', 64))));

        Assert.Contains("no longer matches", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(path));
    }

    private static UpdateRelease CreateRelease() => new(
        "v0.2.0-beta.1",
        SemanticVersion.Parse("0.2.0-beta.1"),
        true,
        new Uri("https://api.github.com/repos/Jeffgarrett37/WhisperDesk/releases/assets/10"),
        new Uri("https://api.github.com/repos/Jeffgarrett37/WhisperDesk/releases/assets/11"));

    private static string ReleasesJson(params string[] versions) =>
        "[" + string.Join(',', versions.Select((version, index) => $$"""
        {
          "tag_name": "v{{version}}",
          "draft": false,
          "prerelease": {{version.Contains('-').ToString().ToLowerInvariant()}},
          "assets": [
            { "name": "WhisperDesk-Setup-{{version}}.exe", "url": "https://api.github.com/repos/Jeffgarrett37/WhisperDesk/releases/assets/{{index * 2 + 1}}" },
            { "name": "SHA256SUMS.txt", "url": "https://api.github.com/repos/Jeffgarrett37/WhisperDesk/releases/assets/{{index * 2 + 2}}" }
          ]
        }
        """)) + "]";

    private sealed class Fixture : IDisposable
    {
        private readonly TemporaryDirectory temporary = new();
        private readonly HttpClient httpClient;

        public Fixture(string currentVersion)
        {
            Paths = new AppDataPaths(temporary.Path);
            Handler = new StubHttpMessageHandler();
            httpClient = new HttpClient(Handler);
            Service = new GitHubUpdateService(httpClient, Paths, AppVersionInfo.FromString(currentVersion));
        }

        public AppDataPaths Paths { get; }

        public StubHttpMessageHandler Handler { get; }

        public GitHubUpdateService Service { get; }

        public void Dispose()
        {
            httpClient.Dispose();
            temporary.Dispose();
        }
    }
}
