using Saraj.Core.Hotkeys;
using Saraj.Platform.Native;

namespace Saraj.Platform.Hotkeys;

/// <summary>
/// Checks whether a shortcut is free on this PC by registering it for a moment and releasing it.
/// A shortcut Saraj itself holds counts as taken, so release it first if that matters.
/// </summary>
public static class HotkeyProbe
{
    private const int ProbeId = 0x5AFF;

    public static bool IsFree(HotkeyGesture gesture)
    {
        ArgumentNullException.ThrowIfNull(gesture);
        var modifiers = (uint)gesture.Modifiers | NativeMethods.MOD_NOREPEAT;
        if (!NativeMethods.RegisterHotKey(IntPtr.Zero, ProbeId, modifiers, (uint)gesture.VirtualKey))
        {
            return false;
        }

        NativeMethods.UnregisterHotKey(IntPtr.Zero, ProbeId);
        return true;
    }
}
