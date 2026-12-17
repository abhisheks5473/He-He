using System.Runtime.InteropServices;
using System.Windows.Interop;
using Saraj.Core.Hotkeys;
using Saraj.Platform.Native;

namespace Saraj.Platform.Hotkeys;

public enum HotkeyRegistrationStatus
{
    Registered,

    /// <summary>Windows or another app already uses this shortcut.</summary>
    AlreadyTaken,

    Failed,
}

public sealed record HotkeyRegistrationResult(HotkeyGesture Gesture, HotkeyRegistrationStatus Status, int Win32Error = 0)
{
    public bool Succeeded => Status == HotkeyRegistrationStatus.Registered;
}

/// <summary>
/// Owns one system-wide shortcut, registered with RegisterHotKey on a message-only window.
/// Create and use it on the UI thread; <see cref="Pressed"/> is raised there.
/// </summary>
public sealed class GlobalHotkey : IDisposable
{
    private static readonly IntPtr HwndMessage = new(-3);

    private readonly HwndSource source;
    private int registeredId;
    private int nextId = 0x5A00;

    public GlobalHotkey()
    {
        var parameters = new HwndSourceParameters("Saraj.Hotkey")
        {
            ParentWindow = HwndMessage,
            WindowStyle = 0,
        };
        source = new HwndSource(parameters);
        source.AddHook(WndProc);
    }

    public event EventHandler? Pressed;

    public HotkeyGesture? Current { get; private set; }

    public HotkeyRegistrationResult Register(HotkeyGesture gesture)
    {
        ArgumentNullException.ThrowIfNull(gesture);
        Unregister();

        var id = nextId++;
        var modifiers = (uint)gesture.Modifiers | NativeMethods.MOD_NOREPEAT;
        if (NativeMethods.RegisterHotKey(source.Handle, id, modifiers, (uint)gesture.VirtualKey))
        {
            registeredId = id;
            Current = gesture;
            return new HotkeyRegistrationResult(gesture, HotkeyRegistrationStatus.Registered);
        }

        var error = Marshal.GetLastPInvokeError();
        var status = error == NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED
            ? HotkeyRegistrationStatus.AlreadyTaken
            : HotkeyRegistrationStatus.Failed;
        return new HotkeyRegistrationResult(gesture, status, error);
    }

    public void Unregister()
    {
        if (registeredId != 0)
        {
            NativeMethods.UnregisterHotKey(source.Handle, registeredId);
            registeredId = 0;
            Current = null;
        }
    }

    public void Dispose()
    {
        Unregister();
        source.RemoveHook(WndProc);
        source.Dispose();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == registeredId && registeredId != 0)
        {
            handled = true;
            Pressed?.Invoke(this, EventArgs.Empty);
        }

        return IntPtr.Zero;
    }
}
