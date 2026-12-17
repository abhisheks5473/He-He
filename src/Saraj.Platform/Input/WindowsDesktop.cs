using Saraj.Core.Actions;
using Saraj.Core.Layout;
using Saraj.Platform.Automation;
using Saraj.Platform.Capture;
using Saraj.Platform.Display;
using Saraj.Platform.Native;
using Saraj.Platform.Windowing;

namespace Saraj.Platform.Input;

/// <summary>The Windows side of the action executor: hit-testing, focus, clipboard, capture, apps and UI Automation.</summary>
public sealed class WindowsDesktop : IDesktopServices, IDisposable
{
    private static readonly TimeSpan StillFor = TimeSpan.FromMilliseconds(300);

    private readonly ScreenStreamer streamer;
    private readonly UiAutomation automation = new();
    private readonly StartApps startApps = new();
    private readonly Func<string?> handOffTemplate;

    /// <param name="handOffTemplate">The coding-agent command from Settings → Actions, with {task}; null for none.</param>
    public WindowsDesktop(ScreenStreamer streamer, Func<string?>? handOffTemplate = null)
    {
        this.streamer = streamer;
        this.handOffTemplate = handOffTemplate ?? (() => null);
    }

    public TargetInfo AtPoint(ScreenPoint point)
    {
        var hit = NativeMethods.WindowFromPoint(new POINT { X = point.X, Y = point.Y });
        var root = hit == IntPtr.Zero ? IntPtr.Zero : NativeMethods.GetAncestor(hit, NativeMethods.GA_ROOT);
        if (root != IntPtr.Zero && ForegroundTracker.IsOwn(root) && WindowTools.IsClickThrough(root))
        {
            // Saraj's own drawings let clicks through; look at the window underneath instead.
            root = WindowList.Snapshot()
                .FirstOrDefault(w => w.Bounds.Contains(point.X, point.Y) && !(WindowList.IsOwnWindow(w) && WindowTools.IsClickThrough(w.Handle)))?.Handle ?? IntPtr.Zero;
        }

        return Describe(root, password: false) with { ControlName = automation.NameAt(point, out var role), ControlRole = role };
    }

    public TargetInfo FocusForKeys()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero || ForegroundTracker.IsOwn(foreground))
        {
            var target = ForegroundTracker.LastOtherWindow;
            if (target == IntPtr.Zero)
            {
                throw new DesktopActionException("There's no app window to send keys to. Open or click the app first.");
            }

            NativeMethods.SetForegroundWindow(target);
            for (var i = 0; i < 15 && NativeMethods.GetForegroundWindow() != target; i++)
            {
                Thread.Sleep(20);
            }

            foreground = NativeMethods.GetForegroundWindow();
            if (foreground != target)
            {
                var name = Describe(target, password: false).AppName;
                throw new DesktopActionException($"Windows didn't let Saraj switch from its panel to {name}. Click {name} (or ask the user to), then try again.");
            }

            // Give the app a moment to put its caret back before keys arrive.
            Thread.Sleep(60);
        }

        var focused = automation.Focused();
        return Describe(foreground, focused.IsPassword) with { ControlName = focused.Name, ControlRole = focused.Role };
    }

    public TargetInfo ElementTarget(string elementId)
    {
        var window = automation.WindowOf(elementId);
        if (window == IntPtr.Zero)
        {
            throw new DesktopActionException($"There's no control {elementId} in the latest ui_snapshot. Take a new snapshot.");
        }

        var (name, role) = automation.Describe(elementId);
        return Describe(window, automation.IsPassword(elementId)) with { ControlName = name, ControlRole = role };
    }

    public async Task<IAsyncDisposable> PutOnClipboardAsync(string text, CancellationToken cancellationToken) =>
        await ClipboardSwap.PutAsync(text, cancellationToken).ConfigureAwait(false);

    public Task<bool> WaitForSettleAsync(TimeSpan limit, CancellationToken cancellationToken) =>
        streamer.WaitForStillAsync(StillFor, limit, cancellationToken);

    public async Task<CapturedImage?> CaptureAsync(int? display, PixelRect? region, CancellationToken cancellationToken)
    {
        string? deviceName = null;
        if (display is { } number)
        {
            deviceName = DisplayNumbered(number).DeviceName;
        }

        var frame = await streamer.CaptureNowAsync(deviceName, region, cancellationToken).ConfigureAwait(false);
        return frame is null ? null : new CapturedImage(frame.Jpeg, frame.Geometry, region is null);
    }

    public string SwitchDisplay(int display)
    {
        var chosen = DisplayNumbered(display);
        streamer.DisplayOverride = chosen.DeviceName;
        return chosen.FriendlyName;
    }

    public Task<IReadOnlyList<string>> AppNamesAsync(CancellationToken cancellationToken) => startApps.NamesAsync(cancellationToken);

    public Task LaunchAsync(string appName, CancellationToken cancellationToken) => startApps.LaunchAsync(appName, cancellationToken);

    public Task<UiSnapshot> SnapshotAsync(CancellationToken cancellationToken)
    {
        var window = WorkingWindow();
        var target = Describe(window, password: false);
        if (target.IsSaraj)
        {
            throw new DesktopActionException("Saraj's own panel is active and no other app window was found.");
        }

        return automation.SnapshotAsync(window, target.AppName, NativeTitle(window), cancellationToken);
    }

    public Task<string> InvokeAsync(string elementId, UiVerb verb, string? value, CancellationToken cancellationToken) =>
        automation.InvokeAsync(elementId, verb, value, cancellationToken);

    public async Task<DesktopContext> ContextAsync(CancellationToken cancellationToken)
    {
        var window = WorkingWindow();
        var target = Describe(window, password: false);

        // While Saraj's panel has focus, UI Automation's focus is in the panel; only ask when another app has it.
        var (role, name, isPassword, selection) = ForegroundTracker.IsOwn(NativeMethods.GetForegroundWindow())
            ? (null, null, false, null)
            : await automation.FocusAsync(cancellationToken).ConfigureAwait(false);
        var displays = Displays.All();
        var streamed = streamer.DisplayOverride is { } pinned
            ? displays.ToList().FindIndex(d => d.DeviceName == pinned) + 1
            : displays.ToList().FindIndex(d => d.Bounds.Contains(NativeCenter(window).X, NativeCenter(window).Y)) + 1;
        return new DesktopContext(
            target.AppName,
            NativeTitle(window),
            role,
            name,
            isPassword,
            selection,
            Displays.CursorPosition() is var (x, y) ? new ScreenPoint(x, y) : default,
            displays.Select(d => $"{d.FriendlyName} {d.Bounds.Width}×{d.Bounds.Height}{(d.IsPrimary ? ", main" : "")}").ToList(),
            Math.Max(1, streamed));
    }

    public Task StartHandOffAsync(string task, CancellationToken cancellationToken)
    {
        var command = HandOffCommand.Build(handOffTemplate(), task, out var error) ?? throw new DesktopActionException(error ?? "No coding-agent command is set up.");
        try
        {
            // "start" opens the command in its own window; the task text was reduced to plain characters.
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c start \"Saraj hand-off\" {command}") { UseShellExecute = false, CreateNoWindow = true });
            Saraj.Core.Logging.Log.Info("Hand-off started.");
            return Task.CompletedTask;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new DesktopActionException($"Windows couldn't run the coding-agent command: {ex.Message}", ex);
        }
    }

    public void Dispose()
    {
        automation.Dispose();
        startApps.Dispose();
    }

    /// <summary>The window you're working in: the foreground one, or the last one before Saraj's panel took focus.</summary>
    private static IntPtr WorkingWindow()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        return foreground != IntPtr.Zero && !ForegroundTracker.IsOwn(foreground) ? foreground : ForegroundTracker.LastOtherWindow;
    }

    private static DisplayInfo DisplayNumbered(int number)
    {
        var displays = Displays.All();
        return number >= 1 && number <= displays.Count
            ? displays[number - 1]
            : throw new DesktopActionException($"There's no display {number}; this PC has {displays.Count}.");
    }

    private static TargetInfo Describe(IntPtr window, bool password)
    {
        if (window == IntPtr.Zero)
        {
            return TargetInfo.Nothing;
        }

        NativeMethods.GetWindowThreadProcessId(window, out var pid);
        var own = pid == (uint)Environment.ProcessId;
        return new TargetInfo(
            WindowList.ProcessPath(pid),
            WindowList.Title(window),
            own,
            !own && ProcessElevation.IsAboveSaraj(pid),
            password);
    }

    private static string NativeTitle(IntPtr window) => window == IntPtr.Zero ? "" : WindowList.Title(window);

    private static (int X, int Y) NativeCenter(IntPtr window) =>
        WindowList.Bounds(window) is { } b ? (b.CenterX, b.CenterY) : Displays.CursorPosition();
}
