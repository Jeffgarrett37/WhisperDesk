using WhisperDesk.App.Services;

namespace WhisperDesk.Tests;

public sealed class HotkeyGestureTests
{
    [Theory]
    [InlineData("Ctrl+Alt+R", "Ctrl+Alt+R")]
    [InlineData("alt+ctrl+m", "Ctrl+Alt+M")]
    [InlineData("Control + Shift + F12", "Ctrl+Shift+F12")]
    [InlineData("Win+Alt+Space", "Alt+Win+Space")]
    [InlineData("Ctrl+Alt+PageUp", "Ctrl+Alt+PageUp")]
    [InlineData("ctrl+alt+5", "Ctrl+Alt+5")]
    public void TryParse_AcceptsValidTextAndFormatsItCanonically(string text, string expected)
    {
        var gesture = HotkeyGesture.TryParse(text);

        Assert.NotNull(gesture);
        Assert.Equal(expected, gesture.Format());
        Assert.Equal(gesture, HotkeyGesture.TryParse(gesture.Format()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("R")]
    [InlineData("Shift+R")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+Ctrl+R")]
    [InlineData("Ctrl+R+M")]
    [InlineData("Ctrl+Alt+")]
    [InlineData("Ctrl+Alt+F25")]
    [InlineData("Ctrl+Alt+Banana")]
    public void TryParse_RejectsInvalidText(string? text) => Assert.Null(HotkeyGesture.TryParse(text));

    [Fact]
    public void TryCreate_MapsVirtualKeysAndModifierFlags()
    {
        var gesture = HotkeyGesture.TryCreate((int)(HotkeyModifiers.Control | HotkeyModifiers.Alt), 0x52);

        Assert.NotNull(gesture);
        Assert.Equal("Ctrl+Alt+R", gesture.Format());
        Assert.Equal(0x52, gesture.VirtualKey);
        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Alt, gesture.Modifiers);
        Assert.Equal("Ctrl+F1", HotkeyGesture.TryCreate((int)HotkeyModifiers.Control, 0x70)?.Format());
        Assert.Equal("Ctrl+F24", HotkeyGesture.TryCreate((int)HotkeyModifiers.Control, 0x87)?.Format());
    }

    [Theory]
    [InlineData(0, 0x52)]
    [InlineData((int)HotkeyModifiers.Shift, 0x52)]
    [InlineData((int)HotkeyModifiers.Control, 0x10)]
    [InlineData((int)HotkeyModifiers.Control, 0xBA)]
    [InlineData(64, 0x52)]
    [InlineData((int)HotkeyModifiers.Control, 0)]
    public void TryCreate_RefusesUnsafeOrUnsupportedCombinations(int modifiers, int virtualKey) =>
        Assert.Null(HotkeyGesture.TryCreate(modifiers, virtualKey));

    [Fact]
    public void WpfModifierKeyValues_MatchTheWin32Flags()
    {
        Assert.Equal((int)System.Windows.Input.ModifierKeys.Alt, (int)HotkeyModifiers.Alt);
        Assert.Equal((int)System.Windows.Input.ModifierKeys.Control, (int)HotkeyModifiers.Control);
        Assert.Equal((int)System.Windows.Input.ModifierKeys.Shift, (int)HotkeyModifiers.Shift);
        Assert.Equal((int)System.Windows.Input.ModifierKeys.Windows, (int)HotkeyModifiers.Windows);
    }
}
