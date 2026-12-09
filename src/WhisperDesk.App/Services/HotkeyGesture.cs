using System.Globalization;

namespace WhisperDesk.App.Services;

/// <summary>
/// Modifier keys of a global hotkey. The values are the Win32 <c>MOD_*</c> flags, which are also the
/// numeric values of WPF's <c>ModifierKeys</c>, so a captured combination converts without a lookup.
/// </summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Windows = 8,
}

/// <summary>
/// A global hotkey: modifiers plus one Windows virtual-key code. This class is pure (no WPF, no Win32
/// calls) so parsing, validation and formatting are unit-testable. Only a key that can be named and
/// round-tripped is accepted: letters, digits, F1-F24, Space and the navigation block.
/// </summary>
public sealed record HotkeyGesture
{
    private const int VkSpace = 0x20;
    private const int VkPageUp = 0x21;
    private const int VkPageDown = 0x22;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkInsert = 0x2D;
    private const int VkDelete = 0x2E;
    private const int VkF1 = 0x70;
    private const int VkF24 = 0x87;

    private static readonly (string Name, int VirtualKey)[] NamedKeys =
    [
        ("Space", VkSpace),
        ("PageUp", VkPageUp),
        ("PageDown", VkPageDown),
        ("End", VkEnd),
        ("Home", VkHome),
        ("Left", VkLeft),
        ("Up", VkUp),
        ("Right", VkRight),
        ("Down", VkDown),
        ("Insert", VkInsert),
        ("Delete", VkDelete),
    ];

    private HotkeyGesture(HotkeyModifiers modifiers, int virtualKey)
    {
        Modifiers = modifiers;
        VirtualKey = virtualKey;
    }

    public HotkeyModifiers Modifiers { get; }

    /// <summary>The Windows virtual-key code of the non-modifier key.</summary>
    public int VirtualKey { get; }

    /// <summary>
    /// Builds a gesture from captured modifier flags and a virtual-key code. Returns null unless the key
    /// is supported and the modifiers include Ctrl, Alt or Windows (a bare letter, or Shift plus a letter,
    /// would be a global typing hook and is refused).
    /// </summary>
    public static HotkeyGesture? TryCreate(int modifiers, int virtualKey)
    {
        const int all = (int)(HotkeyModifiers.Alt | HotkeyModifiers.Control | HotkeyModifiers.Shift | HotkeyModifiers.Windows);
        if ((modifiers & ~all) != 0 || KeyName(virtualKey) is null)
        {
            return null;
        }

        var flags = (HotkeyModifiers)modifiers;
        return (flags & (HotkeyModifiers.Alt | HotkeyModifiers.Control | HotkeyModifiers.Windows)) == 0
            ? null
            : new HotkeyGesture(flags, virtualKey);
    }

    /// <summary>Parses text such as <c>Ctrl+Alt+R</c> (case-insensitive, any order); null when it is not valid.</summary>
    public static HotkeyGesture? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var modifiers = HotkeyModifiers.None;
        var virtualKey = 0;
        foreach (var rawPart in text.Split('+', StringSplitOptions.TrimEntries))
        {
            if (rawPart.Length == 0)
            {
                return null;
            }

            var flag = rawPart.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => HotkeyModifiers.Control,
                "ALT" => HotkeyModifiers.Alt,
                "SHIFT" => HotkeyModifiers.Shift,
                "WIN" or "WINDOWS" => HotkeyModifiers.Windows,
                _ => HotkeyModifiers.None,
            };
            if (flag != HotkeyModifiers.None)
            {
                if ((modifiers & flag) != 0)
                {
                    return null;
                }

                modifiers |= flag;
                continue;
            }

            if (virtualKey != 0 || KeyFromName(rawPart) is not { } key)
            {
                return null;
            }

            virtualKey = key;
        }

        return virtualKey == 0 ? null : TryCreate((int)modifiers, virtualKey);
    }

    /// <summary>The canonical text, always in the order Ctrl+Alt+Shift+Win+key, for example <c>Ctrl+Alt+R</c>.</summary>
    public string Format()
    {
        var parts = new List<string>(5);
        if ((Modifiers & HotkeyModifiers.Control) != 0)
        {
            parts.Add("Ctrl");
        }

        if ((Modifiers & HotkeyModifiers.Alt) != 0)
        {
            parts.Add("Alt");
        }

        if ((Modifiers & HotkeyModifiers.Shift) != 0)
        {
            parts.Add("Shift");
        }

        if ((Modifiers & HotkeyModifiers.Windows) != 0)
        {
            parts.Add("Win");
        }

        parts.Add(KeyName(VirtualKey) ?? VirtualKey.ToString(CultureInfo.InvariantCulture));
        return string.Join('+', parts);
    }

    public override string ToString() => Format();

    private static string? KeyName(int virtualKey)
    {
        if (virtualKey is >= 'A' and <= 'Z' or >= '0' and <= '9')
        {
            return ((char)virtualKey).ToString();
        }

        if (virtualKey is >= VkF1 and <= VkF24)
        {
            return "F" + (virtualKey - VkF1 + 1).ToString(CultureInfo.InvariantCulture);
        }

        foreach (var (name, key) in NamedKeys)
        {
            if (key == virtualKey)
            {
                return name;
            }
        }

        return null;
    }

    private static int? KeyFromName(string name)
    {
        if (name.Length == 1 && char.ToUpperInvariant(name[0]) is var upper and (>= 'A' and <= 'Z' or >= '0' and <= '9'))
        {
            return upper;
        }

        if (name.Length is >= 2 and <= 3 &&
            (name[0] is 'F' or 'f') &&
            int.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) &&
            number is >= 1 and <= 24)
        {
            return VkF1 + number - 1;
        }

        foreach (var (key, virtualKey) in NamedKeys)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                return virtualKey;
            }
        }

        return null;
    }
}
