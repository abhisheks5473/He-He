using Saraj.Core.Capture;
using Saraj.Core.Layout;

namespace Saraj.Core.Actions;

public enum MouseButton
{
    Left,
    Right,
    Middle,
}

public enum ScrollDirection
{
    Up,
    Down,
    Left,
    Right,
}

/// <summary>What <c>ui_invoke</c> does to a control.</summary>
public enum UiVerb
{
    Invoke,
    Toggle,
    Select,
    Expand,
    Collapse,
    Focus,
    SetValue,
}

/// <summary>A point in physical screen pixels (negative on monitors left of or above the main one).</summary>
public readonly record struct ScreenPoint(int X, int Y)
{
    public override string ToString() => $"{X},{Y}";
}

/// <summary>
/// One thing the model asked Saraj to do, already checked and mapped to screen pixels. Both providers' tool calls
/// become these, so the guard and the executor don't depend on the provider.
/// </summary>
public abstract record AgentAction
{
    /// <summary>The tool name the model used, for the log and the result.</summary>
    public string Tool { get; init; } = "";

    /// <summary>
    /// A short description for the log. It never includes text to be typed or pasted, which may be private.
    /// </summary>
    public abstract string Describe();
}

/// <summary>Clicks <see cref="Count"/> times; at the pointer's current place when <see cref="At"/> is null.</summary>
public sealed record ClickAction(ScreenPoint? At, MouseButton Button, int Count, KeyModifiers Modifiers) : AgentAction
{
    /// <summary>The visible label of what the model means to click ("Light"); Saraj lands the click on that control.</summary>
    public string? Target { get; init; }

    /// <summary>
    /// Click only if a control matching <see cref="Target"/> is found: set when the aim may be out of date because the
    /// screen changed after the model planned the click.
    /// </summary>
    public bool MustMatchTarget { get; init; }

    /// <summary>Set by Saraj when it found the control named by <see cref="Target"/>; <see cref="At"/> is then on it.</summary>
    public TargetMatch? Landed { get; init; }

    public override string Describe() => $"{Button} click x{Count}{(At is { } p ? $" at {p}" : " at the pointer")}{(Target is null ? "" : " on a named control")}{Mods(Modifiers)}";

    internal static string Mods(KeyModifiers modifiers) => modifiers == KeyModifiers.None ? "" : $" with {modifiers}";
}

public sealed record MoveAction(ScreenPoint To) : AgentAction
{
    public override string Describe() => $"move pointer to {To}";
}

public sealed record DragAction(ScreenPoint From, ScreenPoint To, KeyModifiers Modifiers) : AgentAction
{
    public override string Describe() => $"drag {From} to {To}{ClickAction.Mods(Modifiers)}";
}

/// <summary>Presses or releases the left button where the pointer is (for drags the model builds itself).</summary>
public sealed record MouseButtonAction(MouseButton Button, bool Down) : AgentAction
{
    public override string Describe() => $"{Button} button {(Down ? "down" : "up")}";
}

public sealed record ScrollAction(ScreenPoint? At, ScrollDirection Direction, int Clicks, KeyModifiers Modifiers) : AgentAction
{
    public override string Describe() => $"scroll {Direction} {Clicks}{(At is { } p ? $" at {p}" : "")}{ClickAction.Mods(Modifiers)}";
}

/// <summary>Ctrl+wheel zoom, the Windows stand-in for a pinch.</summary>
public sealed record ZoomAction(ScreenPoint? At, bool ZoomIn, int Steps) : AgentAction
{
    public override string Describe() => $"zoom {(ZoomIn ? "in" : "out")} {Steps}{(At is { } p ? $" at {p}" : "")}";
}

public sealed record TypeTextAction(string Text, bool PressEnter) : AgentAction
{
    public override string Describe() => $"type {Text.Length} characters{(PressEnter ? " and Enter" : "")}";
}

/// <summary>Pastes through the clipboard (kept out of clipboard history), then puts your clipboard back.</summary>
public sealed record PasteTextAction(string Text) : AgentAction
{
    public override string Describe() => $"paste {Text.Length} characters";
}

public sealed record KeyAction(KeyCombo Combo, int Repeat) : AgentAction
{
    public override string Describe() => $"press {Combo}{(Repeat > 1 ? $" x{Repeat}" : "")}";
}

public sealed record HoldKeyAction(KeyCombo Combo, TimeSpan Duration) : AgentAction
{
    public override string Describe() => $"hold {Combo} for {Duration.TotalSeconds:0.#} s";
}

/// <summary>Waits a fixed time, or until the screen stops changing (up to the time given).</summary>
public sealed record WaitAction(TimeSpan Duration, bool UntilSettled) : AgentAction
{
    public override string Describe() => UntilSettled ? $"wait for the screen to settle (up to {Duration.TotalSeconds:0.#} s)" : $"wait {Duration.TotalSeconds:0.#} s";
}

/// <summary>A fresh still of a display, or a sharper close-up of one area (<see cref="Region"/>, in screen pixels).</summary>
public sealed record ScreenshotAction(int? Display, PixelRect? Region) : AgentAction
{
    public override string Describe() => Region is { } r ? $"close-up of {r}" : Display is { } d ? $"screenshot of display {d}" : "screenshot";
}

/// <summary>Makes another display the one Saraj streams (1 = the first in Windows' order).</summary>
public sealed record SwitchDisplayAction(int Display) : AgentAction
{
    public override string Describe() => $"switch to display {Display}";
}

public sealed record CursorPositionAction : AgentAction
{
    public override string Describe() => "read pointer position";
}

public sealed record LaunchAppAction(string Name) : AgentAction
{
    public override string Describe() => $"launch \"{Name}\"";
}

/// <summary>Opens a Windows Settings page straight from its address (<see cref="SettingsPage"/>), like ms-settings:colors.</summary>
public sealed record OpenSettingsPageAction(string Uri) : AgentAction
{
    public override string Describe() => $"open {Uri}";
}

/// <summary>Windows Settings page addresses: "ms-settings:" and a page name of letters, digits and dashes.</summary>
public static class SettingsPage
{
    public const string Scheme = "ms-settings:";

    /// <summary>The address for a page given as "colors" or "ms-settings:colors" (any case), or null if it isn't one.</summary>
    public static string? Normalize(string? page)
    {
        var text = (page ?? "").Trim().ToLowerInvariant();
        if (text.StartsWith(Scheme, StringComparison.Ordinal))
        {
            text = text[Scheme.Length..];
        }

        return text.Length is > 0 and <= 60 && text.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')
            ? Scheme + text
            : null;
    }

    public static bool IsValid(string? uri) => uri is not null && Normalize(uri) == uri;
}

/// <summary>Opens Start, types the query and optionally opens the top result.</summary>
public sealed record WindowsSearchAction(string Query, bool OpenTopResult) : AgentAction
{
    public override string Describe() => $"Windows search ({Query.Length} characters){(OpenTopResult ? ", open the top result" : "")}";
}

public sealed record SwitchDesktopAction(bool ToTheRight) : AgentAction
{
    public override string Describe() => $"switch virtual desktop {(ToTheRight ? "right" : "left")}";
}

public sealed record UiSnapshotAction : AgentAction
{
    public override string Describe() => "list the controls in the active window";
}

public sealed record UiInvokeAction(string ElementId, UiVerb Verb, string? Value) : AgentAction
{
    public override string Describe() => $"{Verb} {ElementId}{(Value is null ? "" : $" ({Value.Length} characters)")}";
}

public sealed record GetContextAction : AgentAction
{
    public override string Describe() => "read the active app, focus and selection";
}

/// <summary>
/// The outcome of one action, for the model. <see cref="Image"/> is set by screenshots: the live provider gets it
/// as a frame, the turn-based one inside the tool result.
/// </summary>
public sealed record ActionResult(bool Ok, string Message)
{
    public CapturedImage? Image { get; init; }

    /// <summary>Set when Saraj refused for a reason the user should see too (an admin app, a password field).</summary>
    public string? Notice { get; init; }

    public static ActionResult Done(string message = "Done.") => new(true, message);

    public static ActionResult Failed(string message) => new(false, message);

    public static ActionResult Refused(string message, string notice) => new(false, message) { Notice = notice };
}

/// <summary>An image of the screen and how it lines up with the screen.</summary>
/// <param name="IsFullFrame">False for a close-up: the model keeps using the full frame's coordinates.</param>
public sealed record CapturedImage(byte[] Jpeg, FrameGeometry Geometry, bool IsFullFrame);
