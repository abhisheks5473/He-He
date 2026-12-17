namespace Saraj.Core.Hotkeys;

/// <summary>
/// Modifier keys of a global shortcut. The values match the Win32 MOD_* flags
/// used by RegisterHotKey, so they can be passed through unchanged.
/// </summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Ctrl = 0x2,
    Shift = 0x4,
    Win = 0x8,
}
