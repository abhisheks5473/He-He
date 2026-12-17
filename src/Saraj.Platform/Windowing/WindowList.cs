using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Saraj.Core.Layout;
using Saraj.Platform.Display;
using Saraj.Platform.Native;

namespace Saraj.Platform.Windowing;

/// <summary>A visible top-level window, as the screen shows it.</summary>
/// <param name="Bounds">The visible frame in physical pixels (without the invisible resize border).</param>
/// <param name="ProcessPath">Full path of the window's program, or null when Windows won't say (some system processes).</param>
/// <param name="ExcludedFromCapture">The window hides itself from screen capture (like Saraj's own windows).</param>
/// <param name="SeeThrough">Layered or click-through: what's under it may still show in a capture.</param>
public sealed record TopLevelWindow(
    IntPtr Handle,
    uint ProcessId,
    string? ProcessPath,
    string Title,
    PixelRect Bounds,
    bool ExcludedFromCapture,
    bool SeeThrough,
    bool IsToolWindow)
{
    public string ProcessName => ProcessPath is null ? string.Empty : Path.GetFileName(ProcessPath);
}

public static unsafe class WindowList
{
    private static readonly uint OwnProcessId = (uint)Environment.ProcessId;

    /// <summary>
    /// A window's on-screen rectangle in physical pixels, without the invisible resize border.
    /// Cheap enough to call many times a second. Null if the window is gone.
    /// </summary>
    public static PixelRect? Bounds(IntPtr hwnd)
    {
        RECT frame;
        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, &frame, sizeof(RECT)) == 0)
        {
            return Displays.ToPixelRect(frame);
        }

        return NativeMethods.GetWindowRect(hwnd, out var rect) ? Displays.ToPixelRect(rect) : null;
    }

    /// <summary>
    /// Visible, non-minimized, non-cloaked top-level windows in z-order, topmost first.
    /// Windows on other virtual desktops are cloaked, so they're left out.
    /// </summary>
    public static IReadOnlyList<TopLevelWindow> Snapshot()
    {
        var handles = new List<IntPtr>();
        var gc = GCHandle.Alloc(handles);
        try
        {
            NativeMethods.EnumWindows(&OnWindow, GCHandle.ToIntPtr(gc));
        }
        finally
        {
            gc.Free();
        }

        var processPaths = new Dictionary<uint, string?>();
        var result = new List<TopLevelWindow>(handles.Count);
        foreach (var hwnd in handles)
        {
            if (Describe(hwnd, processPaths) is { } window)
            {
                result.Add(window);
            }
        }

        return result;
    }

    /// <summary>The window you're working in, and whether it's one of Saraj's own.</summary>
    public static (IntPtr Handle, bool IsSaraj) Foreground()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return (IntPtr.Zero, false);
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        return (hwnd, pid == OwnProcessId);
    }

    /// <summary>Distinct program file names of the visible windows, for the "hide an app" picker.</summary>
    public static IReadOnlyList<string> RunningAppNames() =>
        Snapshot()
            .Where(w => w.ProcessId != OwnProcessId && !string.IsNullOrEmpty(w.ProcessName) && !w.IsToolWindow)
            .Select(w => w.ProcessName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static bool IsOwnWindow(TopLevelWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return window.ProcessId == OwnProcessId;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnWindow(IntPtr hwnd, IntPtr data)
    {
        ((List<IntPtr>)GCHandle.FromIntPtr(data).Target!).Add(hwnd);
        return 1;
    }

    private static TopLevelWindow? Describe(IntPtr hwnd, Dictionary<uint, string?> processPaths)
    {
        if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
        {
            return null;
        }

        int cloaked = 0;
        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, &cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return null;
        }

        if (Bounds(hwnd) is not { } bounds)
        {
            return null;
        }

        if (bounds.IsEmpty)
        {
            return null;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (!processPaths.TryGetValue(pid, out var path))
        {
            path = ProcessPath(pid);
            processPaths[pid] = path;
        }

        var exStyle = (long)NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        var excluded = NativeMethods.GetWindowDisplayAffinity(hwnd, out var affinity) && affinity != NativeMethods.WDA_NONE;
        var seeThrough = (exStyle & (NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOREDIRECTIONBITMAP)) != 0;

        return new TopLevelWindow(
            hwnd,
            pid,
            path,
            Title(hwnd),
            bounds,
            excluded,
            seeThrough,
            (exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0);
    }

    internal static string Title(IntPtr hwnd)
    {
        var length = NativeMethods.GetWindowTextLength(hwnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        var buffer = new char[length + 1];
        fixed (char* p = buffer)
        {
            var copied = NativeMethods.GetWindowText(hwnd, p, buffer.Length);
            return new string(p, 0, Math.Max(0, copied));
        }
    }

    internal static string? ProcessPath(uint pid)
    {
        var process = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new char[1024];
            var size = (uint)buffer.Length;
            fixed (char* p = buffer)
            {
                return NativeMethods.QueryFullProcessImageName(process, 0, p, ref size) ? new string(p, 0, (int)size) : null;
            }
        }
        finally
        {
            NativeMethods.CloseHandle(process);
        }
    }
}
