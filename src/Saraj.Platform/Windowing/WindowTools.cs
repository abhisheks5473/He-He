using Saraj.Core.Layout;
using Saraj.Platform.Display;
using Saraj.Platform.Native;

namespace Saraj.Platform.Windowing;

public static class WindowTools
{
    /// <summary>
    /// Keeps a window out of every screen capture, including Saraj's own capture that goes to the model.
    /// Works only for windows this process owns (Windows 10 2004 and later).
    /// </summary>
    public static bool ExcludeFromCapture(IntPtr hwnd) =>
        NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);

    public static PixelRect GetBounds(IntPtr hwnd) =>
        NativeMethods.GetWindowRect(hwnd, out var r) ? Displays.ToPixelRect(r) : default;

    /// <summary>Moves a window to a position in physical pixels without resizing or activating it.</summary>
    public static void MoveTo(IntPtr hwnd, int x, int y) =>
        NativeMethods.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            x,
            y,
            0,
            0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

    public static bool BringToFront(IntPtr hwnd) => NativeMethods.SetForegroundWindow(hwnd);

    /// <summary>Gives a standard window a dark title bar to match Saraj's dark theme.</summary>
    public static bool UseDarkTitleBar(IntPtr hwnd)
    {
        var on = 1;
        return NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int)) == 0;
    }

    public static uint GetDpi(IntPtr hwnd)
    {
        var dpi = NativeMethods.GetDpiForWindow(hwnd);
        return dpi == 0 ? 96u : dpi;
    }
}
