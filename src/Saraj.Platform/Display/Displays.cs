using System.Runtime.InteropServices;
using Saraj.Core.Layout;
using Saraj.Platform.Native;

namespace Saraj.Platform.Display;

/// <summary>A monitor, in physical pixels. <see cref="Dpi"/> is 96 at 100% scaling.</summary>
public sealed record DisplayInfo(IntPtr Handle, PixelRect Bounds, PixelRect WorkArea, uint Dpi, bool IsPrimary)
{
    public double Scale => Dpi / 96.0;
}

public static class Displays
{
    public static (int X, int Y) CursorPosition() =>
        NativeMethods.GetCursorPos(out var p) ? (p.X, p.Y) : (0, 0);

    /// <summary>The display under a point, or the nearest one.</summary>
    public static DisplayInfo FromPoint(int x, int y) =>
        Describe(NativeMethods.MonitorFromPoint(new POINT { X = x, Y = y }, NativeMethods.MONITOR_DEFAULTTONEAREST));

    /// <summary>The display that holds most of a window, or the nearest one.</summary>
    public static DisplayInfo FromWindow(IntPtr hwnd) =>
        Describe(NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST));

    public static DisplayInfo UnderCursor()
    {
        var (x, y) = CursorPosition();
        return FromPoint(x, y);
    }

    private static DisplayInfo Describe(IntPtr monitor)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            throw new InvalidOperationException($"GetMonitorInfo failed (error {Marshal.GetLastPInvokeError()}).");
        }

        var dpi = NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0
            ? dpiX
            : 96u;

        return new DisplayInfo(
            monitor,
            ToPixelRect(info.rcMonitor),
            ToPixelRect(info.rcWork),
            dpi,
            (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0);
    }

    internal static PixelRect ToPixelRect(RECT r) => PixelRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom);
}
