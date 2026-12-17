using System.Globalization;

namespace Saraj.Core.Hotkeys;

/// <summary>
/// Maps key names used in shortcut text ("Space", "F5", "K") to Windows virtual-key codes and back.
/// </summary>
public static class KeyNames
{
    private static readonly Dictionary<string, int> NameToVk = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, string> VkToName = [];

    static KeyNames()
    {
        Add("Space", 0x20);
        Add("Enter", 0x0D, "Return");
        Add("Tab", 0x09);
        Add("Esc", 0x1B, "Escape");
        Add("Backspace", 0x08);
        Add("Delete", 0x2E, "Del");
        Add("Insert", 0x2D, "Ins");
        Add("Home", 0x24);
        Add("End", 0x23);
        Add("PageUp", 0x21, "PgUp");
        Add("PageDown", 0x22, "PgDn");
        Add("Left", 0x25);
        Add("Up", 0x26);
        Add("Right", 0x27);
        Add("Down", 0x28);
        Add("PrintScreen", 0x2C, "PrtScn");
        Add("Pause", 0x13);

        for (var c = 'A'; c <= 'Z'; c++)
        {
            Add(c.ToString(), c);
        }

        for (var c = '0'; c <= '9'; c++)
        {
            Add(c.ToString(), c);
        }

        for (var i = 1; i <= 24; i++)
        {
            Add("F" + i.ToString(CultureInfo.InvariantCulture), 0x70 + i - 1);
        }

        Add("Semicolon", 0xBA, ";");
        Add("Plus", 0xBB, "=");
        Add("Comma", 0xBC, ",");
        Add("Minus", 0xBD, "-");
        Add("Period", 0xBE, ".");
        Add("Slash", 0xBF, "/");
        Add("Backtick", 0xC0, "`");
        Add("LeftBracket", 0xDB, "[");
        Add("Backslash", 0xDC, "\\");
        Add("RightBracket", 0xDD, "]");
        Add("Quote", 0xDE, "'");
    }

    public static bool TryGetVirtualKey(string name, out int virtualKey) =>
        NameToVk.TryGetValue(name.Trim(), out virtualKey);

    public static string GetName(int virtualKey) =>
        VkToName.TryGetValue(virtualKey, out var name)
            ? name
            : "0x" + virtualKey.ToString("X2", CultureInfo.InvariantCulture);

    public static bool IsLetter(int virtualKey) => virtualKey is >= 'A' and <= 'Z';

    public static bool IsDigit(int virtualKey) => virtualKey is >= '0' and <= '9';

    public static bool IsFunctionKey(int virtualKey) => virtualKey is >= 0x70 and <= 0x87;

    public static bool IsArrow(int virtualKey) => virtualKey is >= 0x25 and <= 0x28;

    private static void Add(string name, int vk, params string[] aliases)
    {
        NameToVk[name] = vk;
        VkToName[vk] = name;
        foreach (var alias in aliases)
        {
            NameToVk[alias] = vk;
        }
    }
}
