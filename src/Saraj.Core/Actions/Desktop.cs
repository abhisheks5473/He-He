using Saraj.Core.Capture;
using Saraj.Core.Layout;

namespace Saraj.Core.Actions;

/// <summary>
/// Low-level input, as Windows' SendInput offers it. Saraj's own input is tagged so the input hooks
/// (milestone 6) can tell it from yours.
/// </summary>
public interface IInputSink
{
    ScreenPoint Cursor { get; }

    void MoveTo(ScreenPoint point);

    void Button(MouseButton button, bool down);

    /// <summary>One wheel step is 120; positive is up (vertical) or right (horizontal).</summary>
    void Wheel(int delta, bool horizontal);

    void Key(ushort virtualKey, bool down);

    /// <summary>
    /// Presses the key that makes <paramref name="character"/> on the current keyboard layout, adding Shift or
    /// AltGr as needed. False when the layout has no such key.
    /// </summary>
    bool CharacterKey(char character, bool down);

    /// <summary>Types one UTF-16 unit directly, whatever the keyboard layout.</summary>
    void Unicode(char unit, bool down);
}

/// <summary>Waiting, separate so tests can run every timing without sleeping.</summary>
public interface IActionTiming
{
    Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken);
}

public sealed class RealActionTiming : IActionTiming
{
    public static RealActionTiming Instance { get; } = new();

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        delay <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(delay, cancellationToken);
}

/// <summary>The window an action would land in.</summary>
/// <param name="ProcessPath">The program's full path, or null when Windows won't say.</param>
/// <param name="IsSaraj">One of Saraj's own windows (the panel).</param>
/// <param name="Elevated">Runs at a higher integrity level than Saraj (as administrator), so Windows blocks Saraj's input.</param>
/// <param name="PasswordField">The control that would get the keys is a password field.</param>
public sealed record TargetInfo(string? ProcessPath, string? WindowTitle, bool IsSaraj, bool Elevated, bool PasswordField)
{
    public static TargetInfo Nothing { get; } = new(null, null, false, false, false);

    /// <summary>The name of the control under the point, or the focused one for keys ("Send", "Delete").</summary>
    public string? ControlName { get; init; }

    /// <summary>The control's role ("button", "edit", "list item").</summary>
    public string? ControlRole { get; init; }

    /// <summary>The program's file name, lower case ("outlook.exe"), or "".</summary>
    public string ProcessName => string.IsNullOrEmpty(ProcessPath) ? "" : Path.GetFileName(ProcessPath).ToLowerInvariant();

    public string AppName => string.IsNullOrEmpty(ProcessPath) ? "that app" : Path.GetFileNameWithoutExtension(ProcessPath);
}

/// <summary>One control from UI Automation.</summary>
/// <param name="Id">Short id for <c>ui_invoke</c>, valid until the next snapshot ("e12").</param>
/// <param name="Value">The control's value, never filled in for password fields.</param>
public sealed record UiElement(string Id, string Role, string Name, string? Value, PixelRect Bounds, bool Enabled, bool IsPassword, IReadOnlyList<UiVerb> Verbs);

/// <param name="Total">How many controls were found before the list was cut short.</param>
public sealed record UiSnapshot(string App, string WindowTitle, IReadOnlyList<UiElement> Elements, int Total);

/// <summary>What "this" probably refers to: the active app, the focused control, the selection and the pointer.</summary>
public sealed record DesktopContext(
    string App,
    string WindowTitle,
    string? FocusRole,
    string? FocusName,
    bool FocusIsPassword,
    string? SelectedText,
    ScreenPoint PointerAt,
    IReadOnlyList<string> Displays,
    int StreamedDisplay);

/// <summary>A desktop operation couldn't be done; the message is for the model.</summary>
public sealed class DesktopActionException : Exception
{
    public DesktopActionException()
    {
    }

    public DesktopActionException(string message)
        : base(message)
    {
    }

    public DesktopActionException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>Windows services the executor needs beyond raw input. All may throw <see cref="DesktopActionException"/>.</summary>
public interface IDesktopServices
{
    /// <summary>The window under a screen point.</summary>
    TargetInfo AtPoint(ScreenPoint point);

    /// <summary>
    /// The window keys would go to. When Saraj's own panel has focus (you just typed to Saraj), the window you were
    /// using before is brought back to the front first.
    /// </summary>
    TargetInfo FocusForKeys();

    /// <summary>The window a control from the last snapshot belongs to, with its password flag.</summary>
    TargetInfo ElementTarget(string elementId);

    /// <summary>
    /// Puts text on the clipboard, kept out of clipboard history and cloud sync. Disposing puts your own
    /// clipboard back.
    /// </summary>
    Task<IAsyncDisposable> PutOnClipboardAsync(string text, CancellationToken cancellationToken);

    /// <summary>True once the screen stops changing; false if it's still changing after <paramref name="limit"/>.</summary>
    Task<bool> WaitForSettleAsync(TimeSpan limit, CancellationToken cancellationToken);

    /// <summary>A display (1-based; null for the one being streamed), or a close-up of a screen region.</summary>
    Task<CapturedImage?> CaptureAsync(int? display, PixelRect? region, CancellationToken cancellationToken);

    /// <summary>Streams another display from now on. Returns its name.</summary>
    string SwitchDisplay(int display);

    /// <summary>Apps in the Start menu, by name.</summary>
    Task<IReadOnlyList<string>> AppNamesAsync(CancellationToken cancellationToken);

    Task LaunchAsync(string appName, CancellationToken cancellationToken);

    Task<UiSnapshot> SnapshotAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Controls whose name may match <paramref name="label"/>, with their screen bounds, in the window under
    /// <paramref name="near"/> and the windows around it (menus and drop-down lists often open as their own windows).
    /// Empty when UI Automation can't tell in time; <see cref="TargetMatcher"/> picks among them.
    /// </summary>
    Task<IReadOnlyList<UiElement>> FindNamedAsync(string label, ScreenPoint near, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<UiElement>>([]);

    /// <summary>Acts on a control from the last snapshot. Returns what happened, for the model.</summary>
    Task<string> InvokeAsync(string elementId, UiVerb verb, string? value, CancellationToken cancellationToken);

    /// <summary>Opens a Windows Settings page by its address (ms-settings:…), and waits for it to come to the front.</summary>
    Task OpenSettingsPageAsync(string uri, CancellationToken cancellationToken) =>
        Task.FromException(new DesktopActionException("Opening Settings pages directly isn't available here."));

    Task<DesktopContext> ContextAsync(CancellationToken cancellationToken);

    /// <summary>Runs the coding-agent command you set up, with the task filled in. Only after your approval.</summary>
    Task StartHandOffAsync(string task, CancellationToken cancellationToken);
}

/// <summary>
/// The hard checks every action passes before any input is sent: administrator apps, hidden apps, Saraj's own
/// panel and password fields. <see cref="Safety.SafetyRules"/> adds the review and block rules on top.
/// </summary>
public static class TargetGuard
{
    /// <summary>Apps that need your approval before Saraj opens them (the rules send these to a review).</summary>
    private static readonly string[] SensitiveApps =
    [
        "terminal", "windows terminal", "powershell", "windows powershell", "pwsh", "command prompt", "cmd",
        "registry editor", "regedit", "task scheduler", "group policy", "services",
    ];

    /// <param name="typing">True when the action types text (into the focused control).</param>
    public static ActionResult? Check(TargetInfo target, BlockList blocked, bool typing)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(blocked);
        var app = target.AppName;
        if (target.Elevated)
        {
            return ActionResult.Refused(
                $"{app} is running as administrator, and Windows doesn't let Saraj control it. Tell the user they can do this step themselves.",
                $"{app} runs as administrator, so Windows won't let Saraj control it. Do this step yourself.");
        }

        if (blocked.IsBlocked(target.ProcessPath, target.WindowTitle))
        {
            return ActionResult.Refused(
                $"The user has hidden {app} from Saraj, so Saraj won't act in it.",
                $"Saraj won't act in {app} because you hid it from Saraj.");
        }

        if (target.IsSaraj)
        {
            return ActionResult.Failed("That point is on Saraj's own panel, which isn't in your frames. Ask the user to move the panel if it covers what you need.");
        }

        if (typing && target.PasswordField)
        {
            return ActionResult.Refused(
                "That's a password field. Saraj never types passwords; ask the user to type it themselves.",
                "Saraj doesn't type into password fields. Type it yourself.");
        }

        return null;
    }

    /// <summary>True for apps that can change the system (terminals, the registry editor and the like).</summary>
    public static bool IsSensitiveApp(string appName)
    {
        ArgumentNullException.ThrowIfNull(appName);
        var name = AppMatcher.Normalize(appName);
        return SensitiveApps.Any(s => name == s || name.StartsWith(s + " ", StringComparison.Ordinal));
    }
}
