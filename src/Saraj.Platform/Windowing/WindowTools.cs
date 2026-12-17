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

    /// <summary>Places and sizes a window in physical pixels without activating it or changing its z-order.</summary>
    public static void SetBounds(IntPtr hwnd, PixelRect bounds) =>
        NativeMethods.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

    /// <summary>
    /// Makes a window an overlay: never activated by clicks or shown in Alt+Tab, and, when <paramref name="clickThrough"/>
    /// is set, invisible to the mouse so clicks land on whatever is underneath.
    /// </summary>
    public static void MakeOverlay(IntPtr hwnd, bool clickThrough)
    {
        var style = (long)NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        style |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        if (clickThrough)
        {
            style |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_LAYERED;
        }

        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(style));
    }

    /// <summary>True for a window that lets clicks through (Saraj's overlay).</summary>
    public static bool IsClickThrough(IntPtr hwnd)
    {
        var style = (long)NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        return (style & NativeMethods.WS_EX_TRANSPARENT) != 0 && (style & NativeMethods.WS_EX_LAYERED) != 0;
    }

    public static bool BringToFront(IntPtr hwnd) => NativeMethods.SetForegroundWindow(hwnd);

    /// <summary>
    /// Gives the keyboard back to one of Saraj's windows after it acted in another app. Windows lets a process take the
    /// foreground only in some cases, so this briefly joins the active window's input to make the switch.
    /// </summary>
    public static bool TakeFocus(IntPtr hwnd)
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == hwnd)
        {
            return true;
        }

        var theirs = NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var ours = NativeMethods.GetCurrentThreadId();
        var attached = theirs != 0 && theirs != ours && NativeMethods.AttachThreadInput(ours, theirs, true);
        try
        {
            return NativeMethods.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                NativeMethods.AttachThreadInput(ours, theirs, false);
            }
        }
    }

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
