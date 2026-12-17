using System.Globalization;
using System.Text;

namespace Saraj.Core.Actions;

/// <summary>Modifier keys held during a key press or a click.</summary>
[Flags]
public enum KeyModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>Windows virtual-key codes Saraj uses. Plain numbers, so the action logic stays testable without Windows.</summary>
public static class VirtualKeys
{
    public const ushort Back = 0x08;
    public const ushort Tab = 0x09;
    public const ushort Return = 0x0D;
    public const ushort Shift = 0x10;
    public const ushort Control = 0x11;
    public const ushort Menu = 0x12;
    public const ushort Pause = 0x13;
    public const ushort CapsLock = 0x14;
    public const ushort Escape = 0x1B;
    public const ushort Space = 0x20;
    public const ushort PageUp = 0x21;
    public const ushort PageDown = 0x22;
    public const ushort End = 0x23;
    public const ushort Home = 0x24;
    public const ushort Left = 0x25;
    public const ushort Up = 0x26;
    public const ushort Right = 0x27;
    public const ushort Down = 0x28;
    public const ushort PrintScreen = 0x2C;
    public const ushort Insert = 0x2D;
    public const ushort Delete = 0x2E;
    public const ushort LeftWin = 0x5B;
    public const ushort Apps = 0x5D;
    public const ushort F1 = 0x70;
    public const ushort NumLock = 0x90;
    public const ushort ScrollLock = 0x91;
    public const ushort BrowserBack = 0xA6;
    public const ushort BrowserForward = 0xA7;
    public const ushort BrowserRefresh = 0xA8;
    public const ushort VolumeMute = 0xAD;
    public const ushort VolumeDown = 0xAE;
    public const ushort VolumeUp = 0xAF;
    public const ushort MediaNext = 0xB0;
    public const ushort MediaPrevious = 0xB1;
    public const ushort MediaStop = 0xB2;
    public const ushort MediaPlayPause = 0xB3;

    /// <summary>The key for a modifier, in the order they're pressed: Win, Ctrl, Alt, Shift.</summary>
    public static IEnumerable<ushort> For(KeyModifiers modifiers)
    {
        if (modifiers.HasFlag(KeyModifiers.Win))
        {
            yield return LeftWin;
        }

        if (modifiers.HasFlag(KeyModifiers.Ctrl))
        {
            yield return Control;
        }

        if (modifiers.HasFlag(KeyModifiers.Alt))
        {
            yield return Menu;
        }

        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            yield return Shift;
        }
    }
}

/// <summary>
/// A key with its modifiers, such as "ctrl+shift+t", "Return" or "alt+F4". The key is either a virtual key or a
/// character (like "/" or "+") that Windows maps to a key on the current keyboard layout. A combo can also be
/// modifiers only ("shift"), for holding during a click.
/// </summary>
public sealed record KeyCombo(KeyModifiers Modifiers, ushort? VirtualKey, char? Character)
{
    private static readonly Dictionary<string, ushort> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["enter"] = VirtualKeys.Return, ["return"] = VirtualKeys.Return, ["kpenter"] = VirtualKeys.Return,
        ["tab"] = VirtualKeys.Tab, ["esc"] = VirtualKeys.Escape, ["escape"] = VirtualKeys.Escape,
        ["space"] = VirtualKeys.Space, ["spacebar"] = VirtualKeys.Space,
        ["backspace"] = VirtualKeys.Back, ["back"] = VirtualKeys.Back,
        ["delete"] = VirtualKeys.Delete, ["del"] = VirtualKeys.Delete,
        ["insert"] = VirtualKeys.Insert, ["ins"] = VirtualKeys.Insert,
        ["home"] = VirtualKeys.Home, ["end"] = VirtualKeys.End,
        ["pageup"] = VirtualKeys.PageUp, ["pgup"] = VirtualKeys.PageUp, ["prior"] = VirtualKeys.PageUp,
        ["pagedown"] = VirtualKeys.PageDown, ["pgdn"] = VirtualKeys.PageDown, ["next"] = VirtualKeys.PageDown,
        ["up"] = VirtualKeys.Up, ["arrowup"] = VirtualKeys.Up, ["down"] = VirtualKeys.Down, ["arrowdown"] = VirtualKeys.Down,
        ["left"] = VirtualKeys.Left, ["arrowleft"] = VirtualKeys.Left, ["right"] = VirtualKeys.Right, ["arrowright"] = VirtualKeys.Right,
        ["capslock"] = VirtualKeys.CapsLock, ["numlock"] = VirtualKeys.NumLock, ["scrolllock"] = VirtualKeys.ScrollLock,
        ["printscreen"] = VirtualKeys.PrintScreen, ["print"] = VirtualKeys.PrintScreen, ["prtsc"] = VirtualKeys.PrintScreen,
        ["snapshot"] = VirtualKeys.PrintScreen, ["pause"] = VirtualKeys.Pause, ["break"] = VirtualKeys.Pause,
        ["apps"] = VirtualKeys.Apps, ["menu"] = VirtualKeys.Apps, ["contextmenu"] = VirtualKeys.Apps,
        ["volumeup"] = VirtualKeys.VolumeUp, ["volumedown"] = VirtualKeys.VolumeDown,
        ["volumemute"] = VirtualKeys.VolumeMute, ["mute"] = VirtualKeys.VolumeMute,
        ["mediaplaypause"] = VirtualKeys.MediaPlayPause, ["playpause"] = VirtualKeys.MediaPlayPause,
        ["medianext"] = VirtualKeys.MediaNext, ["nexttrack"] = VirtualKeys.MediaNext,
        ["mediaprevious"] = VirtualKeys.MediaPrevious, ["mediaprev"] = VirtualKeys.MediaPrevious, ["prevtrack"] = VirtualKeys.MediaPrevious,
        ["mediastop"] = VirtualKeys.MediaStop,
        ["browserback"] = VirtualKeys.BrowserBack, ["browserforward"] = VirtualKeys.BrowserForward, ["browserrefresh"] = VirtualKeys.BrowserRefresh,
    };

    private static readonly Dictionary<string, char> NamedCharacters = new(StringComparer.OrdinalIgnoreCase)
    {
        ["plus"] = '+', ["minus"] = '-', ["equal"] = '=', ["equals"] = '=', ["comma"] = ',', ["period"] = '.',
        ["dot"] = '.', ["slash"] = '/', ["backslash"] = '\\', ["semicolon"] = ';', ["colon"] = ':',
        ["quote"] = '\'', ["apostrophe"] = '\'', ["doublequote"] = '"', ["grave"] = '`', ["backtick"] = '`',
        ["bracketleft"] = '[', ["bracketright"] = ']', ["braceleft"] = '{', ["braceright"] = '}',
        ["asterisk"] = '*', ["underscore"] = '_', ["question"] = '?', ["exclam"] = '!', ["at"] = '@',
        ["numbersign"] = '#', ["hash"] = '#', ["dollar"] = '$', ["percent"] = '%', ["ampersand"] = '&',
        ["parenleft"] = '(', ["parenright"] = ')', ["less"] = '<', ["greater"] = '>', ["bar"] = '|', ["tilde"] = '~',
    };

    private static readonly Dictionary<string, KeyModifiers> ModifierNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = KeyModifiers.Ctrl, ["control"] = KeyModifiers.Ctrl, ["ctl"] = KeyModifiers.Ctrl,
        ["alt"] = KeyModifiers.Alt, ["option"] = KeyModifiers.Alt,
        ["shift"] = KeyModifiers.Shift,
        ["win"] = KeyModifiers.Win, ["windows"] = KeyModifiers.Win, ["super"] = KeyModifiers.Win,
        ["meta"] = KeyModifiers.Win, ["cmd"] = KeyModifiers.Win, ["command"] = KeyModifiers.Win,
    };

    /// <summary>True when there's a key to press, not only modifiers.</summary>
    public bool HasKey => VirtualKey is not null || Character is not null;

    /// <summary>Parses "ctrl+s", "Return", "alt+Tab", "ctrl++" or "shift". Null with a reason when it can't.</summary>
    public static KeyCombo? Parse(string? text, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "No key given.";
            return null;
        }

        var parts = SplitCombo(text.Trim());
        var modifiers = KeyModifiers.None;
        ushort? vk = null;
        char? ch = null;
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var isLast = i == parts.Count - 1;
            // A modifier on its own ("shift", "win") or at the end ("ctrl+shift") is held or tapped by itself.
            if (ModifierNames.TryGetValue(part, out var modifier))
            {
                modifiers |= modifier;
                continue;
            }

            if (!isLast)
            {
                error = $"\"{part}\" isn't a modifier key. Put modifiers first, joined with +, like ctrl+shift+t.";
                return null;
            }

            if (!TryKey(part, out vk, out ch))
            {
                error = $"Unknown key \"{part}\".";
                return null;
            }
        }

        return new KeyCombo(modifiers, vk, ch);
    }

    /// <summary>Parses modifiers only, like "ctrl+shift", for holding during a click. Null input means none.</summary>
    public static KeyModifiers? ParseModifiers(string? text, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return KeyModifiers.None;
        }

        var combo = Parse(text, out error);
        if (combo is null)
        {
            return null;
        }

        if (combo.HasKey)
        {
            error = $"\"{text}\" should be modifier keys only (shift, ctrl, alt, win).";
            return null;
        }

        return combo.Modifiers;
    }

    public override string ToString()
    {
        var text = new StringBuilder();
        foreach (var (flag, name) in new[] { (KeyModifiers.Win, "win"), (KeyModifiers.Ctrl, "ctrl"), (KeyModifiers.Alt, "alt"), (KeyModifiers.Shift, "shift") })
        {
            if (Modifiers.HasFlag(flag))
            {
                text.Append(text.Length > 0 ? "+" : "").Append(name);
            }
        }

        var key = Character is { } c ? c.ToString() : VirtualKey is { } v ? KeyName(v) : null;
        if (key is not null)
        {
            text.Append(text.Length > 0 ? "+" : "").Append(key);
        }

        return text.ToString();
    }

    private static string KeyName(ushort vk) => vk switch
    {
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= VirtualKeys.F1 and <= VirtualKeys.F1 + 23 => "F" + (vk - VirtualKeys.F1 + 1).ToString(CultureInfo.InvariantCulture),
        _ => Named.FirstOrDefault(p => p.Value == vk).Key ?? $"0x{vk:X2}",
    };

    /// <summary>Splits on "+", treating a "+" that follows another "+" (as in "ctrl++") as the plus key.</summary>
    private static List<string> SplitCombo(string text)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '+' && current.Length > 0)
            {
                parts.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
        {
            parts.Add(current.ToString().Trim());
        }

        return parts;
    }

    private static bool TryKey(string name, out ushort? vk, out char? ch)
    {
        vk = null;
        ch = null;
        var squashed = name.Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        if (name.Length == 1)
        {
            var c = name[0];
            if (char.IsAsciiLetter(c))
            {
                vk = (ushort)char.ToUpperInvariant(c);
            }
            else if (char.IsAsciiDigit(c))
            {
                vk = c;
            }
            else
            {
                ch = c;
            }

            return true;
        }

        if (Named.TryGetValue(squashed, out var named))
        {
            vk = named;
            return true;
        }

        if (NamedCharacters.TryGetValue(squashed, out var character))
        {
            ch = character;
            return true;
        }

        if ((squashed[0] is 'f' or 'F') && int.TryParse(squashed.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var f) && f is >= 1 and <= 24)
        {
            vk = (ushort)(VirtualKeys.F1 + f - 1);
            return true;
        }

        return false;
    }
}
