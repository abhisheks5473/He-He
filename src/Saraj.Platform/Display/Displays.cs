using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Saraj.Core.Layout;
using Saraj.Platform.Native;

namespace Saraj.Platform.Display;

/// <summary>
/// A monitor, in physical pixels. <see cref="Dpi"/> is 96 at 100% scaling.
/// <see cref="DeviceName"/> (such as "\\.\DISPLAY1") identifies it while it stays connected.
/// </summary>
public sealed record DisplayInfo(IntPtr Handle, PixelRect Bounds, PixelRect WorkArea, uint Dpi, bool IsPrimary, string DeviceName)
{
    public double Scale => Dpi / 96.0;

    /// <summary>"Display 2" for "\\.\DISPLAY2".</summary>
    public string FriendlyName
    {
        get
        {
            var digits = new string(DeviceName.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
            return digits.Length > 0 ? $"Display {digits}" : DeviceName;
        }
    }
}

public static unsafe class Displays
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

    /// <summary>Every connected display, primary first, then left to right.</summary>
    public static IReadOnlyList<DisplayInfo> All()
    {
        var handles = new List<IntPtr>();
        var gc = GCHandle.Alloc(handles);
        try
        {
            NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, &OnMonitor, GCHandle.ToIntPtr(gc));
        }
        finally
        {
            gc.Free();
        }

        return handles
            .Select(Describe)
            .OrderByDescending(d => d.IsPrimary)
            .ThenBy(d => d.Bounds.Left)
            .ThenBy(d => d.Bounds.Top)
            .ToList();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnMonitor(IntPtr monitor, IntPtr hdc, RECT* clip, IntPtr data)
    {
        ((List<IntPtr>)GCHandle.FromIntPtr(data).Target!).Add(monitor);
        return 1;
    }

    private static DisplayInfo Describe(IntPtr monitor)
    {
        var info = new MONITORINFO { cbSize = sizeof(MONITORINFO) };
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
            (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0,
            info.DeviceName);
    }

    internal static PixelRect ToPixelRect(RECT r) => PixelRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom);
}
