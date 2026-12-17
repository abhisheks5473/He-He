using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Saraj.Platform.Native;

namespace Saraj.Platform.Input;

/// <summary>
/// Remembers the last window you used that isn't one of Saraj's own. When you type a request into Saraj's panel,
/// the panel has the keyboard; before Saraj types for you, that window is brought back to the front.
/// Start it on a thread with a message loop (the UI thread).
/// </summary>
public static unsafe class ForegroundTracker
{
    private static IntPtr hook;
    private static IntPtr lastOther;

    /// <summary>The last foreground window from another app, or zero.</summary>
    public static IntPtr LastOtherWindow
    {
        get
        {
            var current = NativeMethods.GetForegroundWindow();
            if (current != IntPtr.Zero && !IsOwn(current))
            {
                return current;
            }

            return lastOther != IntPtr.Zero && NativeMethods.IsWindow(lastOther) ? lastOther : IntPtr.Zero;
        }
    }

    public static void Start()
    {
        if (hook != IntPtr.Zero)
        {
            return;
        }

        var current = NativeMethods.GetForegroundWindow();
        if (current != IntPtr.Zero && !IsOwn(current))
        {
            lastOther = current;
        }

        hook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero,
            &OnForeground, 0, 0, NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
    }

    public static void Stop()
    {
        if (hook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(hook);
            hook = IntPtr.Zero;
        }
    }

    internal static bool IsOwn(IntPtr hwnd)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnForeground(IntPtr winEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint eventThread, uint eventTime)
    {
        if (hwnd != IntPtr.Zero)
        {
            lastOther = hwnd;
        }
    }
}
