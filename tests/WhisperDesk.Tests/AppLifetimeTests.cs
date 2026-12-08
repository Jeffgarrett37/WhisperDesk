using WhisperDesk.App.Services;

namespace WhisperDesk.Tests;

public sealed class AppLifetimeTests
{
    [Fact]
    public void ExitIsNotRequested_Initially()
    {
        Assert.False(new AppLifetime().IsExitRequested);
    }

    [Fact]
    public void MarkExiting_SetsTheFlag_WithoutTouchingAnyWindow()
    {
        var lifetime = new AppLifetime();

        lifetime.MarkExiting();

        Assert.True(lifetime.IsExitRequested);
    }
}

public sealed class CommandLineTests
{
    [Theory]
    [InlineData("--quit")]
    [InlineData("--QUIT")]
    [InlineData("--Quit")]
    public void QuitSwitch_IsRecognisedCaseInsensitively(string argument)
    {
        Assert.True(CommandLine.IsQuit([argument]));
        Assert.True(CommandLine.IsQuit(["--other", argument]));
    }

    [Theory]
    [InlineData("/quit")]
    [InlineData("-quit")]
    [InlineData("quit")]
    [InlineData("--quit-now")]
    [InlineData("--probe-runtimes")]
    [InlineData("")]
    public void OtherArguments_AreNotQuit(string argument)
    {
        Assert.False(CommandLine.IsQuit([argument]));
    }

    [Fact]
    public void NoArguments_IsNotQuit()
    {
        Assert.False(CommandLine.IsQuit([]));
        Assert.False(CommandLine.IsQuit(null));
    }
}
