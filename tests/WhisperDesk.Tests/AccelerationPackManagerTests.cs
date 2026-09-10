using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Xml.Linq;
using WhisperDesk.Core.Storage;
using WhisperDesk.Transcription.Acceleration;

namespace WhisperDesk.Tests;

public sealed class AccelerationPackManagerTests
{
    [Fact]
    public void PinnedPackVersion_MatchesWhisperNetPackageVersion()
    {
        var packagesPath = Path.Combine(RepositoryPaths.Root, "Directory.Packages.props");
        var document = XDocument.Load(packagesPath);
        var whisperNet = document
            .Descendants("PackageVersion")
            .Single(element => string.Equals((string?)element.Attribute("Include"), "Whisper.net", StringComparison.Ordinal));

        Assert.Equal(CudaAccelerationPackManager.PinnedPackVersion, (string?)whisperNet.Attribute("Version"));
    }

    [Fact]
    public void ExtractAllowlistedNatives_HappyPath_WritesOnlyTheFiveNatives()
    {
        using var archive = BuildArchive(entries =>
        {
            foreach (var name in CudaAccelerationPackManager.NativeFileNames)
            {
                entries[$"build/win-x64/{name}"] = Encoding.UTF8.GetBytes($"native:{name}");
            }

            entries["build/Whisper.net.Runtime.Cuda.Windows.targets"] = Encoding.UTF8.GetBytes("<Project />");
            entries["[Content_Types].xml"] = Encoding.UTF8.GetBytes("<Types />");
            entries["lib/net10.0/placeholder.txt"] = Encoding.UTF8.GetBytes("ignored");
        });

        using var target = new TemporaryDirectory();
        CudaAccelerationPackManager.ExtractAllowlistedNatives(archive, target.Path);

        var written = Directory.GetFiles(target.Path).Select(Path.GetFileName).OrderBy(name => name).ToArray();
        Assert.Equal(CudaAccelerationPackManager.NativeFileNames.OrderBy(name => name).ToArray(), written);
        Assert.Equal("native:whisper.dll", File.ReadAllText(Path.Combine(target.Path, "whisper.dll")));
    }

    [Fact]
    public void ExtractAllowlistedNatives_RejectsPathTraversalEntry()
    {
        using var archive = BuildArchive(entries =>
            entries["build/win-x64/../../escape.dll"] = Encoding.UTF8.GetBytes("evil"));

        using var target = new TemporaryDirectory();
        var nested = Path.Combine(target.Path, "inner");
        Directory.CreateDirectory(nested);

        Assert.Throws<InvalidOperationException>(() =>
            CudaAccelerationPackManager.ExtractAllowlistedNatives(archive, nested));
        Assert.False(File.Exists(Path.Combine(target.Path, "escape.dll")));
    }

    [Fact]
    public void ExtractAllowlistedNatives_RejectsNonAllowlistedEntry()
    {
        using var archive = BuildArchive(entries =>
        {
            entries["build/win-x64/whisper.dll"] = Encoding.UTF8.GetBytes("ok");
            entries["build/win-x64/malware.dll"] = Encoding.UTF8.GetBytes("no");
        });

        using var target = new TemporaryDirectory();
        Assert.Throws<InvalidOperationException>(() =>
            CudaAccelerationPackManager.ExtractAllowlistedNatives(archive, target.Path));
    }

    [Fact]
    public async Task DownloadAsync_HashMismatch_AbortsAndCleansUp()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var handler = new StubHttpMessageHandler();
        using var wrongPayload = BuildArchive(entries =>
        {
            foreach (var name in CudaAccelerationPackManager.NativeFileNames)
            {
                entries[$"build/win-x64/{name}"] = Encoding.UTF8.GetBytes(name);
            }
        });
        handler.EnqueueBytes(wrongPayload.ToArray());

        var manager = new CudaAccelerationPackManager(new HttpClient(handler), paths);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => manager.DownloadAsync());
        Assert.Contains("SHA-256", exception.Message, StringComparison.Ordinal);
        Assert.False(manager.IsInstalled);
        Assert.False(File.Exists(Path.Combine(paths.RuntimesDirectory, "cuda.nupkg.part")));
        Assert.False(Directory.Exists(CudaAccelerationPackManager.GetInstallDirectory(paths) + ".part"));
    }

    [Fact]
    public async Task DeleteAsync_RemovesAnInstalledPack()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        var installDirectory = CudaAccelerationPackManager.GetInstallDirectory(paths);
        Directory.CreateDirectory(installDirectory);
        foreach (var name in CudaAccelerationPackManager.NativeFileNames)
        {
            await File.WriteAllTextAsync(Path.Combine(installDirectory, name), "x");
        }

        var manager = new CudaAccelerationPackManager(new HttpClient(new StubHttpMessageHandler()), paths);
        Assert.True(manager.IsInstalled);

        await manager.DeleteAsync();

        Assert.False(manager.IsInstalled);
        Assert.False(Directory.Exists(installDirectory));
    }

    private static MemoryStream BuildArchive(Action<Dictionary<string, byte[]>> configure)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        configure(entries);

        var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = archive.CreateEntry(name);
                using var stream = entry.Open();
                stream.Write(content);
            }
        }

        buffer.Position = 0;
        return buffer;
    }
}
