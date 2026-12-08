namespace WhisperDesk.Tests;

public sealed class LicenseFilesTests
{
    /// <summary>The MIT licence and the third-party notices exist at the root and ship with the app.</summary>
    [Fact]
    public void LicenseAndNoticesExistAndShipWithTheApp()
    {
        var license = File.ReadAllText(Path.Combine(RepositoryPaths.Root, "LICENSE"));
        Assert.StartsWith("MIT License", license, StringComparison.Ordinal);

        var notices = File.ReadAllText(Path.Combine(RepositoryPaths.Root, "THIRD-PARTY-NOTICES.txt"));
        foreach (var component in new[] { "NAudio", "Whisper.net", "whisper.cpp", "sherpa-onnx", "ONNX Runtime", "Serilog", "Inter", "Silero", "pyannote", "3D-Speaker" })
        {
            Assert.Contains(component, notices, StringComparison.Ordinal);
        }

        var project = File.ReadAllText(Path.Combine(RepositoryPaths.Root, "src", "WhisperDesk.App", "WhisperDesk.App.csproj"));
        Assert.Contains(@"<Content Include=""..\..\LICENSE"" Link=""LICENSE.txt""", project, StringComparison.Ordinal);
        Assert.Contains(@"<Content Include=""..\..\THIRD-PARTY-NOTICES.txt"" Link=""THIRD-PARTY-NOTICES.txt""", project, StringComparison.Ordinal);
    }
}
