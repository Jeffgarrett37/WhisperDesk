using WhisperDesk.Core.Storage;
using WhisperDesk.Update;

namespace WhisperDesk.Tests;

public sealed class UpdateCredentialStoreTests
{
    [Fact]
    public async Task Store_RoundTripsOverwritesAndClearsCurrentUserCredential()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var store = new DpapiUpdateCredentialStore(paths);

        await store.SaveAsync("first-secret");
        Assert.Equal("first-secret", await store.LoadAsync());
        Assert.DoesNotContain("first-secret", Convert.ToBase64String(await File.ReadAllBytesAsync(paths.UpdateTokenFile)));

        await store.SaveAsync("replacement-secret");
        Assert.Equal("replacement-secret", await store.LoadAsync());

        await store.ClearAsync();
        Assert.Null(await store.LoadAsync());
        Assert.False(File.Exists(paths.UpdateTokenFile));
    }

    [Fact]
    public async Task Load_CorruptOrForeignFile_IsTreatedAsNoToken()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        Directory.CreateDirectory(paths.RootDirectory);
        await File.WriteAllBytesAsync(paths.UpdateTokenFile, [1, 2, 3, 4]);

        var token = await new DpapiUpdateCredentialStore(paths).LoadAsync();

        Assert.Null(token);
    }
}
