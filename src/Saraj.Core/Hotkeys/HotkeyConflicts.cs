namespace Saraj.Core.Hotkeys;

public enum ConflictSeverity
{
    /// <summary>No known clash.</summary>
    None,

    /// <summary>Allowed, but it takes a key combination away from some apps or keyboard layouts.</summary>
    Warning,

    /// <summary>Windows itself uses it. Saraj won't offer it.</summary>
    Reserved,
}

public sealed record HotkeyConflict(ConflictSeverity Severity, string Description)
{
    public static HotkeyConflict None { get; } = new(ConflictSeverity.None, string.Empty);
}

/// <summary>
/// Checks a shortcut against keyboard shortcuts that Windows 11 documents, and common app shortcuts.
/// Registration can still fail if another app has taken the shortcut; that is checked at runtime.
/// </summary>
public static class HotkeyConflicts
{
    private const HotkeyModifiers Win = HotkeyModifiers.Win;
    private const HotkeyModifiers Ctrl = HotkeyModifiers.Ctrl;
    private const HotkeyModifiers Alt = HotkeyModifiers.Alt;
    private const HotkeyModifiers Shift = HotkeyModifiers.Shift;

    private const int Space = 0x20;
    private const int Tab = 0x09;
    private const int Esc = 0x1B;
    private const int Delete = 0x2E;
    private const int F4 = 0x73;
    private const int Enter = 0x0D;
    private const int PrintScreen = 0x2C;

    private static readonly Dictionary<(HotkeyModifiers, int), string> WindowsShortcuts = new()
    {
        [(Ctrl, Space)] = "Windows uses Ctrl+Space to turn the Chinese input method on and off.",
        [(Alt, Space)] = "Windows uses Alt+Space to open the window menu.",
        [(Win, Space)] = "Windows uses Win+Space to switch keyboard layouts.",
        [(Win | Shift, Space)] = "Windows uses Win+Shift+Space to switch keyboard layouts.",
        [(Win | Ctrl, Space)] = "Windows uses Win+Ctrl+Space to switch input options.",
        [(Alt, Tab)] = "Windows uses Alt+Tab to switch apps.",
        [(Ctrl | Alt, Tab)] = "Windows uses Ctrl+Alt+Tab to switch apps.",
        [(Alt, Esc)] = "Windows uses Alt+Esc to cycle windows.",
        [(Ctrl, Esc)] = "Windows uses Ctrl+Esc to open Start.",
        [(Ctrl | Shift, Esc)] = "Windows uses Ctrl+Shift+Esc to open Task Manager.",
        [(Ctrl | Alt, Delete)] = "Windows reserves Ctrl+Alt+Delete.",
        [(Alt, F4)] = "Windows uses Alt+F4 to close windows.",
        [(Win | Ctrl, 0x25)] = "Windows uses Win+Ctrl+Left to switch virtual desktops.",
        [(Win | Ctrl, 0x27)] = "Windows uses Win+Ctrl+Right to switch virtual desktops.",
        [(Win | Ctrl, 'D')] = "Windows uses Win+Ctrl+D to add a virtual desktop.",
        [(Win | Ctrl, F4)] = "Windows uses Win+Ctrl+F4 to close a virtual desktop.",
        [(Win | Ctrl, 'C')] = "Windows uses Win+Ctrl+C for color filters.",
        [(Win | Ctrl, 'F')] = "Windows uses Win+Ctrl+F to find PCs on a network.",
        [(Win | Ctrl, 'Q')] = "Windows uses Win+Ctrl+Q to open Quick Assist.",
        [(Win | Ctrl, Enter)] = "Windows uses Win+Ctrl+Enter to turn Narrator on and off.",
        [(Win | Shift, 'S')] = "Windows uses Win+Shift+S for screen snips.",
        [(Win | Shift, 'M')] = "Windows uses Win+Shift+M to restore minimized windows.",
        [(Win | Shift, 'V')] = "Windows uses Win+Shift+V to move through notifications.",
        [(Win | Alt, 'B')] = "Windows uses Win+Alt+B to turn HDR on and off.",
        [(Win | Alt, 'D')] = "Windows uses Win+Alt+D to show the date and time.",
        [(Win | Alt, 'G')] = "Windows uses Win+Alt+G to record the last moments of a game.",
        [(Win | Alt, 'H')] = "Windows uses Win+Alt+H in voice typing.",
        [(Win | Alt, 'K')] = "Windows uses Win+Alt+K to mute the microphone in calls.",
        [(Win | Alt, 'R')] = "Windows uses Win+Alt+R to start or stop recording.",
        [(Win | Alt, 'T')] = "Windows uses Win+Alt+T to show or hide the recording timer.",
        [(Win | Alt, PrintScreen)] = "Windows uses Win+Alt+PrintScreen to save a game screenshot.",
        [(Win | Alt, Enter)] = "Windows uses Win+Alt+Enter to open taskbar settings.",
        [(Win | Alt, 0x26)] = "Windows uses Win+Alt+Up to snap a window to the top half.",
        [(Win | Alt, 0x28)] = "Windows uses Win+Alt+Down to snap a window to the bottom half.",
    };

    public static HotkeyConflict Check(HotkeyGesture gesture)
    {
        ArgumentNullException.ThrowIfNull(gesture);
        var mods = gesture.Modifiers;
        var vk = gesture.VirtualKey;

        if (WindowsShortcuts.TryGetValue((mods, vk), out var known))
        {
            return new HotkeyConflict(ConflictSeverity.Reserved, known);
        }

        // Win plus a single key: Windows uses nearly all of these (Win+E, Win+L, Win+1, Win+Up, ...).
        if (mods == Win)
        {
            return new HotkeyConflict(ConflictSeverity.Reserved, "Windows uses most Win+key shortcuts.");
        }

        // Win+Shift+arrow and Win+number variants move windows or open taskbar apps.
        if (mods.HasFlag(Win) && (KeyNames.IsArrow(vk) || KeyNames.IsDigit(vk)) && mods != (Win | Alt | Ctrl | Shift))
        {
            return new HotkeyConflict(ConflictSeverity.Reserved, "Windows uses Win with arrows and numbers to move windows and open taskbar apps.");
        }

        if (mods == (Ctrl | Shift) && vk == Space)
        {
            return new HotkeyConflict(ConflictSeverity.Warning, "Word, Excel and code editors use Ctrl+Shift+Space. Saraj would take it away from them.");
        }

        if (mods == (Ctrl | Alt))
        {
            return new HotkeyConflict(ConflictSeverity.Warning, "On keyboards with an AltGr key (German or French layouts, for example), Ctrl+Alt is the same as AltGr, so this can block typing a character.");
        }

        if (mods == Ctrl && (KeyNames.IsLetter(vk) || KeyNames.IsDigit(vk)))
        {
            return new HotkeyConflict(ConflictSeverity.Warning, "Most apps use Ctrl+letter shortcuts, such as Ctrl+C to copy.");
        }

        if (mods == Alt && (KeyNames.IsLetter(vk) || KeyNames.IsDigit(vk)))
        {
            return new HotkeyConflict(ConflictSeverity.Warning, "Apps use Alt+letter to open menus.");
        }

        return HotkeyConflict.None;
    }
}
