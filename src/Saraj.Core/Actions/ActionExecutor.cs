using System.Globalization;
using System.Text;
using Saraj.Core.Capture;
using Saraj.Core.Logging;
using Saraj.Core.Safety;

namespace Saraj.Core.Actions;

/// <summary>
/// Carries out the model's actions one at a time: checks the target first, then sends input at the chosen speed.
/// Any key or button it pressed is released if an action fails or is stopped part-way, so Ctrl or a mouse button
/// is never left held down.
/// </summary>
public sealed class ActionExecutor : IDisposable
{
    /// <summary>Longest text typed key by key; longer text should be pasted.</summary>
    public const int MaxTypedLength = 2000;

    public const int MaxPastedLength = 100_000;

    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StartMenuOpen = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan SearchResults = TimeSpan.FromMilliseconds(900);
    private static readonly TimeSpan PasteRead = TimeSpan.FromMilliseconds(300);

    /// <summary>After an app's window comes to the front (Windows desktop waits for that), how long it may keep drawing.</summary>
    private static readonly TimeSpan LaunchSettle = TimeSpan.FromSeconds(1);

    private readonly IInputSink input;
    private readonly IDesktopServices desktop;
    private readonly IActionTiming timing;
    private readonly Func<SpeedProfile> speed;
    private readonly Func<BlockList> blocked;
    private readonly SemaphoreSlim oneAtATime = new(1, 1);
    private readonly List<ushort> heldKeys = [];
    private readonly List<MouseButton> heldButtons = [];
    private readonly Lock heldGate = new();
    private readonly IReviewGate? review;
    private readonly DeleteLimiter deletes;
    private readonly Func<TimeSpan> clock;
    private readonly Func<bool> teachMode;

    /// <param name="review">Asks you to approve reviewed actions; without one, reviewed actions are refused.</param>
    /// <param name="deletes">Counts deletes across the session (a fresh one when null).</param>
    /// <param name="clock">Time for the delete limiter (a running stopwatch when null).</param>
    public ActionExecutor(
        IInputSink input,
        IDesktopServices desktop,
        IActionTiming timing,
        Func<SpeedProfile> speed,
        Func<BlockList> blocked,
        IReviewGate? review = null,
        DeleteLimiter? deletes = null,
        Func<TimeSpan>? clock = null,
        Func<bool>? teachMode = null)
    {
        this.teachMode = teachMode ?? (() => false);
        this.input = input;
        this.desktop = desktop;
        this.timing = timing;
        this.speed = speed;
        this.blocked = blocked;
        this.review = review;
        this.deletes = deletes ?? new DeleteLimiter();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        this.clock = clock ?? (() => watch.Elapsed);
    }

    /// <summary>
    /// Runs one action. <paramref name="mapper"/> converts positions for messages back to the model (null when
    /// no frame has been sent yet). Being stopped returns a result saying so, after releasing anything held.
    /// </summary>
    public async Task<ActionResult> RunAsync(AgentAction action, CoordinateMapper? mapper, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        try
        {
            await oneAtATime.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return ActionResult.Failed("Stopped before it started.");
        }

        try
        {
            Log.Info($"Action: {action.Describe()}.");

            // A named click lands on its control first, so the safety rules judge what will really be clicked.
            if (action is ClickAction { At: not null, Target: not null } aimed)
            {
                var (landed, missed) = await AimAsync(aimed, mapper, cancellationToken).ConfigureAwait(false);
                if (missed is not null)
                {
                    return missed;
                }

                action = landed;
            }

            var (refusal, isDelete) = await ApproveAsync(action, cancellationToken).ConfigureAwait(false);
            if (refusal is not null)
            {
                Log.Info($"Action not done: {refusal.Notice ?? "refused by a safety rule or the user"}.");
                return refusal;
            }

            var result = await RunCoreAsync(action, mapper, cancellationToken).ConfigureAwait(false);
            if (result.Ok && isDelete)
            {
                deletes.Record(clock());
            }
            if (!result.Ok)
            {
                Log.Info($"Action not done: {(result.Notice ?? "see the model's result")}.");
            }

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            ReleaseAll();
            Log.Info("Action stopped part-way.");
            return ActionResult.Failed("Stopped part-way through.");
        }
        catch (DesktopActionException ex)
        {
            ReleaseAll();
            return ActionResult.Failed(ex.Message);
        }
        finally
        {
            oneAtATime.Release();
        }
    }

    /// <summary>Releases every key and button Saraj is holding (on stop, on session end, after a failure).</summary>
    public void ReleaseAll()
    {
        lock (heldGate)
        {
            // Best effort: if Windows refuses one release (it locked meanwhile), still try the rest.
            for (var i = heldKeys.Count - 1; i >= 0; i--)
            {
                var vk = heldKeys[i];
                TryRelease(() => input.Key(vk, down: false));
            }

            foreach (var button in heldButtons)
            {
                TryRelease(() => input.Button(button, down: false));
            }

            heldKeys.Clear();
            heldButtons.Clear();
        }
    }

    private static void TryRelease(Action release)
    {
        try
        {
            release();
        }
        catch (DesktopActionException ex)
        {
            Log.Warn($"Couldn't release a held key or button: {ex.Message}");
        }
    }

    public void Dispose()
    {
        ReleaseAll();
        oneAtATime.Dispose();
    }

    /// <summary>
    /// The safety step before any input: the target checks, then the rule table, the delete limiter and, for a
    /// reviewed action, your answer. Returns a refusal, or null to go ahead (and whether it counts as a delete).
    /// </summary>
    private async Task<(ActionResult? Refusal, bool IsDelete)> ApproveAsync(AgentAction action, CancellationToken ct)
    {
        if (teachMode() && IsInput(action))
        {
            return (ActionResult.Failed("Teach mode is on: point and explain (point_to, notes, panels) and let the user do the clicking and typing. Use set_mode do only if they ask you to do it."), false);
        }

        TargetInfo? target = action switch
        {
            ClickAction click => desktop.AtPoint(click.At ?? input.Cursor),
            UiInvokeAction invoke => desktop.ElementTarget(invoke.ElementId),
            KeyAction or TypeTextAction or PasteTextAction or HoldKeyAction => desktop.FocusForKeys(),
            LaunchAppAction or OpenSettingsPageAction or WindowsSearchAction or HandOffAction => TargetInfo.Nothing,
            _ => null,
        };
        if (target is null)
        {
            return (null, false);
        }

        var typing = action is TypeTextAction or PasteTextAction or UiInvokeAction { Verb: UiVerb.SetValue };
        if (target != TargetInfo.Nothing && TargetGuard.Check(target, blocked(), typing) is { } guarded)
        {
            return (guarded, false);
        }

        var verdict = SafetyRules.Judge(action, target);
        if (verdict.IsDelete)
        {
            var limit = deletes.Next(clock());
            if (limit == VerdictKind.Block)
            {
                return (ActionResult.Refused(
                    $"Saraj has already deleted {deletes.Total} things this session, so further deletes are blocked until the session ends. Tell the user; they can carry on themselves.",
                    "Saraj stopped deleting: it reached its limit for this session. Delete the rest yourself, or start a new session."), false);
            }

            if (limit == VerdictKind.Review && verdict.Kind == VerdictKind.Allow)
            {
                verdict = verdict with
                {
                    Kind = VerdictKind.Review,
                    Rule = "repeated-delete",
                    Reason = $"Saraj has deleted {DeleteLimiter.ReviewAfter} or more things in the last minute.",
                    Summary = $"Delete again in {target.AppName}",
                };
            }
        }

        switch (verdict.Kind)
        {
            case VerdictKind.Block:
                Log.Info($"Safety rule {verdict.Rule}: blocked.");
                return (ActionResult.Refused(verdict.Reason, verdict.Reason.Replace("Saraj never types those; ask the user to enter it.", "Type it yourself.", StringComparison.Ordinal)), false);
            case VerdictKind.Review:
                var summary = verdict.Summary ?? action.Describe();
                Log.Info($"Safety rule {verdict.Rule}: asking the user.");
                if (!await AskAsync(new ReviewRequest(summary, verdict.Reason, verdict.Rule), ct).ConfigureAwait(false))
                {
                    return (ActionResult.Failed($"The user said no to: {summary}. Don't do it another way unless they ask."), false);
                }

                return (null, verdict.IsDelete);
            default:
                return (null, verdict.IsDelete);
        }
    }

    /// <summary>Actions that send input; teach mode refuses them.</summary>
    public static bool IsInput(AgentAction action) => action is ClickAction or MoveAction or DragAction or MouseButtonAction or ScrollAction
        or ZoomAction or TypeTextAction or PasteTextAction or KeyAction or HoldKeyAction or LaunchAppAction or OpenSettingsPageAction or WindowsSearchAction
        or SwitchDesktopAction or UiInvokeAction or HandOffAction;

    /// <summary>Asks you through the review card. No card (or a stop) is a no.</summary>
    private async Task<bool> AskAsync(ReviewRequest request, CancellationToken ct)
    {
        if (review is null)
        {
            Log.Info("An action needed approval, but there's no way to ask; refused.");
            return false;
        }

        var approved = await review.RequestAsync(request, ct).ConfigureAwait(false);
        Log.Info(approved ? "The user approved the action." : "The user declined the action.");
        return approved;
    }

    private async Task<ActionResult> RunCoreAsync(AgentAction action, CoordinateMapper? mapper, CancellationToken ct)
    {
        var profile = speed();
        switch (action)
        {
            case ClickAction click:
                return await ClickAsync(click, profile, mapper, ct).ConfigureAwait(false);
            case MoveAction move:
                if (Guard(desktop.AtPoint(move.To), typing: false, allowSaraj: true) is { } moveRefusal)
                {
                    return moveRefusal;
                }

                await MovePointerAsync(move.To, profile, ct).ConfigureAwait(false);
                return ActionResult.Done($"Pointer at {Where(move.To, mapper)}.");
            case DragAction drag:
                return await DragAsync(drag, profile, mapper, ct).ConfigureAwait(false);
            case MouseButtonAction button:
                return await ButtonAsync(button, profile, ct).ConfigureAwait(false);
            case ScrollAction scroll:
                return await ScrollAsync(scroll.At, scroll.Direction, scroll.Clicks, scroll.Modifiers, profile, ct).ConfigureAwait(false);
            case ZoomAction zoom:
                var zoomed = await ScrollAsync(zoom.At, zoom.ZoomIn ? ScrollDirection.Up : ScrollDirection.Down, zoom.Steps, KeyModifiers.Ctrl, profile, ct).ConfigureAwait(false);
                return zoomed.Ok ? ActionResult.Done($"Zoomed {(zoom.ZoomIn ? "in" : "out")} {zoom.Steps} step{(zoom.Steps == 1 ? "" : "s")} with Ctrl+wheel.") : zoomed;
            case TypeTextAction type:
                return await TypeAsync(type, profile, ct).ConfigureAwait(false);
            case PasteTextAction paste:
                return await PasteAsync(paste, profile, ct).ConfigureAwait(false);
            case KeyAction key:
                return await KeysAsync(key, profile, ct).ConfigureAwait(false);
            case HoldKeyAction hold:
                return await HoldAsync(hold, profile, ct).ConfigureAwait(false);
            case WaitAction wait:
                return await WaitAsync(wait, ct).ConfigureAwait(false);
            case ScreenshotAction shot:
                return await ScreenshotAsync(shot, ct).ConfigureAwait(false);
            case SwitchDisplayAction display:
                return ActionResult.Done($"Now streaming {desktop.SwitchDisplay(display.Display)}. The next frame comes from it.");
            case CursorPositionAction:
                var cursor = input.Cursor;
                return mapper?.FromScreen(cursor.X, cursor.Y) is { } p
                    ? ActionResult.Done(string.Create(CultureInfo.InvariantCulture, $"X={p.X}, Y={p.Y}"))
                    : ActionResult.Done("The pointer is on another display.");
            case OpenSettingsPageAction page:
                await desktop.OpenSettingsPageAsync(page.Uri, ct).ConfigureAwait(false);
                return ActionResult.Done($"Opened {page.Uri}.");
            case LaunchAppAction launch:
                return await LaunchAsync(launch, ct).ConfigureAwait(false);
            case WindowsSearchAction search:
                return await SearchAsync(search, profile, ct).ConfigureAwait(false);
            case SwitchDesktopAction switchDesktop:
                await PressComboAsync(new KeyCombo(KeyModifiers.Win | KeyModifiers.Ctrl, switchDesktop.ToTheRight ? VirtualKeys.Right : VirtualKeys.Left, null), profile, ct).ConfigureAwait(false);
                await timing.DelayAsync(profile.Settle, ct).ConfigureAwait(false);
                return ActionResult.Done($"Switched to the virtual desktop on the {(switchDesktop.ToTheRight ? "right" : "left")} (nothing happens if there isn't one).");
            case UiSnapshotAction:
                return ActionResult.Done(FormatSnapshot(await desktop.SnapshotAsync(ct).ConfigureAwait(false), mapper));
            case UiInvokeAction invoke:
                if (Guard(desktop.ElementTarget(invoke.ElementId), typing: invoke.Verb == UiVerb.SetValue) is { } invokeRefusal)
                {
                    return invokeRefusal;
                }

                var said = await desktop.InvokeAsync(invoke.ElementId, invoke.Verb, invoke.Value, ct).ConfigureAwait(false);
                await timing.DelayAsync(profile.Settle, ct).ConfigureAwait(false);
                return ActionResult.Done(said);
            case HandOffAction handOff:
                await desktop.StartHandOffAsync(handOff.Task, ct).ConfigureAwait(false);
                return ActionResult.Done("Handed the task to the coding agent; it opens in its own window.");
            case GetContextAction:
                return ActionResult.Done(FormatContext(await desktop.ContextAsync(ct).ConfigureAwait(false), mapper));
            default:
                return ActionResult.Failed($"Saraj can't do {action.Tool} yet.");
        }
    }

    /// <summary>
    /// Moves a named click onto the control with that label near the aim, if UI Automation finds one. A click whose aim
    /// may be out of date (<see cref="ClickAction.MustMatchTarget"/>) is refused when nothing matches.
    /// </summary>
    private async Task<(ClickAction Click, ActionResult? Refusal)> AimAsync(ClickAction click, CoordinateMapper? mapper, CancellationToken ct)
    {
        var aim = click.At!.Value;
        var label = click.Target!;
        var found = await desktop.FindNamedAsync(label, aim, ct).ConfigureAwait(false);
        var display = mapper?.Frame.Display ?? new Layout.PixelRect(aim.X - 960, aim.Y - 540, 1920, 1080);
        var aimOnControl = TargetMatcher.IsControlRole(desktop.AtPoint(aim).ControlRole);
        var match = TargetMatcher.Choose(found, label, aim, display, aimOnControl);
        Log.Info(match is null
            ? $"Named click: no matching control among {found.Count} found; {(click.MustMatchTarget ? "not clicking (the aim may be out of date)" : "clicking where the model aimed")}."
            : $"Named click: matched a {match.Element.Role} (quality {match.Quality}, {match.Distance} px from the aim).");
        if (match is null)
        {
            return click.MustMatchTarget
                ? (click, ActionResult.Failed($"Not clicked: you planned this click before your previous step changed the screen, and nothing labelled \"{label}\" is near your aim now. Look at the new frame and aim again."))
                : (click, null);
        }

        return (click with { At = match.ClickAt, Landed = match }, null);
    }

    private async Task<ActionResult> ClickAsync(ClickAction click, SpeedProfile profile, CoordinateMapper? mapper, CancellationToken ct)
    {
        var target = click.At ?? input.Cursor;
        var under = desktop.AtPoint(target);
        if (Guard(under, typing: false) is { } refusal)
        {
            return refusal;
        }

        if (click.At is { } at)
        {
            await MovePointerAsync(at, profile, ct).ConfigureAwait(false);
        }

        await PressModifiersAsync(click.Modifiers, ct).ConfigureAwait(false);
        var count = Math.Clamp(click.Count, 1, 3);
        for (var i = 0; i < count; i++)
        {
            Press(click.Button);
            await timing.DelayAsync(profile.ClickHold, ct).ConfigureAwait(false);
            Release(click.Button);
            if (i < count - 1)
            {
                await timing.DelayAsync(profile.DoubleClickGap, ct).ConfigureAwait(false);
            }
        }

        ReleaseModifiers(click.Modifiers);
        await timing.DelayAsync(profile.Settle, ct).ConfigureAwait(false);
        var kind = count switch { 2 => "Double-clicked", 3 => "Triple-clicked", _ => click.Button == MouseButton.Left ? "Clicked" : $"{click.Button}-clicked" };
        return ActionResult.Done(ClickReport(kind, target, under, click, mapper));
    }

    /// <summary>
    /// What a click hit, in words for the model: the control's name and role, and whether Saraj moved the click onto the
    /// control it named. When the click hit something unnamed, it says so, which is often a sign it missed.
    /// </summary>
    internal static string ClickReport(string kind, ScreenPoint at, TargetInfo under, ClickAction click, CoordinateMapper? mapper)
    {
        var where = Where(at, mapper);
        var app = string.IsNullOrEmpty(under.ProcessPath) ? "" : $" in {under.AppName}";
        if (click.Landed is { } landed)
        {
            var named = $"\"{landed.Element.Name}\" ({landed.Element.Role})";
            return landed.Moved && click.Target is not null
                ? $"{kind} {named}{app} at {where}. Your aim was just off it, so Saraj clicked its centre."
                : $"{kind} {named}{app} at {where}.";
        }

        var hit = !string.IsNullOrWhiteSpace(under.ControlName)
            ? $"\"{under.ControlName.Trim()}\"{(under.ControlRole is { Length: > 0 } role ? $" ({role})" : "")}"
            : under.ControlRole is { Length: > 0 } unnamedRole ? $"an unnamed {unnamedRole}" : "something Windows couldn't name";
        var report = $"{kind} at {where}, on {hit}{app}.";
        if (click.Target is { } wanted)
        {
            report += $" Windows lists no control labelled \"{wanted}\" near there, so Saraj clicked exactly where you aimed. If the new frame shows it missed, aim again.";
        }
        else if (string.IsNullOrWhiteSpace(under.ControlName))
        {
            report += " If the new frame shows nothing happened, it probably missed: aim again and give target, the control's label.";
        }

        return report;
    }

    private async Task<ActionResult> DragAsync(DragAction drag, SpeedProfile profile, CoordinateMapper? mapper, CancellationToken ct)
    {
        if (Guard(desktop.AtPoint(drag.From), typing: false) is { } fromRefusal)
        {
            return fromRefusal;
        }

        if (Guard(desktop.AtPoint(drag.To), typing: false) is { } toRefusal)
        {
            return toRefusal;
        }

        await MovePointerAsync(drag.From, profile, ct).ConfigureAwait(false);
        await PressModifiersAsync(drag.Modifiers, ct).ConfigureAwait(false);
        Press(MouseButton.Left);
        await timing.DelayAsync(profile.ClickHold, ct).ConfigureAwait(false);

        // Apps start a drag only after the pointer moves a few pixels with the button down, so move in steps even at Fast.
        var slow = profile with { PointerSteps = Math.Max(profile.PointerSteps, 8), PointerTravel = profile.PointerTravel * 1.5 };
        await MovePointerAsync(drag.To, slow, ct).ConfigureAwait(false);
        await timing.DelayAsync(profile.ClickHold, ct).ConfigureAwait(false);
        Release(MouseButton.Left);
        ReleaseModifiers(drag.Modifiers);
        await timing.DelayAsync(profile.Settle, ct).ConfigureAwait(false);
        return ActionResult.Done($"Dragged from {Where(drag.From, mapper)} to {Where(drag.To, mapper)}.");
    }

    private async Task<ActionResult> ButtonAsync(MouseButtonAction action, SpeedProfile profile, CancellationToken ct)
    {
        if (action.Down)
        {
            if (Guard(desktop.AtPoint(input.Cursor), typing: false) is { } refusal)
            {
                return refusal;
            }

            Press(action.Button);
        }
        else
        {
            Release(action.Button);
        }

        await timing.DelayAsync(profile.ClickHold, ct).ConfigureAwait(false);
        return ActionResult.Done($"{action.Button} button {(action.Down ? "down" : "up")}.");
    }

    private async Task<ActionResult> ScrollAsync(ScreenPoint? at, ScrollDirection direction, int clicks, KeyModifiers modifiers, SpeedProfile profile, CancellationToken ct)
    {
        var target = at ?? input.Cursor;
        if (Guard(desktop.AtPoint(target), typing: false) is { } refusal)
        {
            return refusal;
        }

        if (at is { } point)
        {
            await MovePointerAsync(point, profile, ct).ConfigureAwait(false);
        }

        await PressModifiersAsync(modifiers, ct).ConfigureAwait(false);
        var count = Math.Clamp(clicks, 1, 50);
        var delta = direction is ScrollDirection.Up or ScrollDirection.Right ? 120 : -120;
        var horizontal = direction is ScrollDirection.Left or ScrollDirection.Right;
        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            input.Wheel(delta, horizontal);
            await timing.DelayAsync(profile.ScrollGap, ct).ConfigureAwait(false);
        }

        ReleaseModifiers(modifiers);
        await timing.DelayAsync(profile.Settle, ct).ConfigureAwait(false);
        return ActionResult.Done($"Scrolled {direction.ToString().ToLowerInvariant()} {count} step{(count == 1 ? "" : "s")}.");
    }

    private async Task<ActionResult> TypeAsync(TypeTextAction type, SpeedProfile profile, CancellationToken ct)
    {
        if (type.Text.Length > MaxTypedLength)
        {
            return ActionResult.Failed($"That's {type.Text.Length} characters; type at most {MaxTypedLength} at a time, or use paste_text for long text.");
        }

        if (Guard(desktop.FocusForKeys(), typing: true) is { } refusal)
        {
            return refusal;
        }

        var text = type.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        for (var i = 0; i < text.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            switch (text[i])
            {
                case '\n':
                    await TapAsync(VirtualKeys.Return, profile, ct).ConfigureAwait(false);
                    break;
                case '\t':
                    await TapAsync(VirtualKeys.Tab, profile, ct).ConfigureAwait(false);
                    break;
                default:
                    input.Unicode(text[i], down: true);
                    input.Unicode(text[i], down: false);
                    break;
            }

            if (i < text.Length - 1)
            {
                await timing.DelayAsync(profile.KeyInterval, ct).ConfigureAwait(false);
            }
        }

        if (type.PressEnter)
        {
            await timing.DelayAsync(profile.KeyInterval, ct).ConfigureAwait(false);
            await TapAsync(VirtualKeys.Return, profile, ct).ConfigureAwait(false);
        }

        await timing.DelayAsync(profile.Settle, ct).ConfigureAwait(false);
        return ActionResult.Done($"Typed {type.Text.Length} characters{(type.PressEnter ? " and pressed Enter" : "")}.");
    }

    private async Task<ActionResult> PasteAsync(PasteTextAction paste, SpeedProfile profile, CancellationToken ct)
    {
        if (paste.Text.Length > MaxPastedLength)
        {
            return ActionResult.Failed($"That's {paste.Text.Length} characters; paste at most {MaxPastedLength} at a time.");
        }

        if (Guard(desktop.FocusForKeys(), typing: true) is { } refusal)
        {
            return refusal;
        }

        var clipboard = await desktop.PutOnClipboardAsync(paste.Text, ct).ConfigureAwait(false);
        await using (clipboard.ConfigureAwait(false))
        {
            await PressComboAsync(new KeyCombo(KeyModifiers.Ctrl, 'V', null), profile, ct).ConfigureAwait(false);

            // The app reads the clipboard after it gets the keys; wait before putting yours back.
            await timing.DelayAsync(PasteRead, ct).ConfigureAwait(false);
        }

        await timing.DelayAsync(profile.Settle, ct).ConfigureAwait(false);
        return ActionResult.Done($"Pasted {paste.Text.Length} characters. Your clipboard was put back.");
    }

    private async Task<ActionResult> KeysAsync(KeyAction key, SpeedProfile profile, CancellationToken ct)
    {
        if (Guard(desktop.FocusForKeys(), typing: false) is { } refusal)
        {
            return refusal;
        }

        var repeat = Math.Clamp(key.Repeat, 1, 100);
        for (var i = 0; i < repeat; i++)
        {
            await PressComboAsync(key.Combo, profile, ct).ConfigureAwait(false);
            if (i < repeat - 1)
            {
                await timing.DelayAsync(profile.KeyInterval, ct).ConfigureAwait(false);
            }
        }

        await timing.DelayAsync(profile.Settle, ct).ConfigureAwait(false);
        return ActionResult.Done($"Pressed {key.Combo}{(repeat > 1 ? $" {repeat} times" : "")}.");
    }

    private async Task<ActionResult> HoldAsync(HoldKeyAction hold, SpeedProfile profile, CancellationToken ct)
    {
        if (Guard(desktop.FocusForKeys(), typing: false) is { } refusal)
        {
            return refusal;
        }

        var duration = Clamp(hold.Duration, MaxWait);
        await PressModifiersAsync(hold.Combo.Modifiers, ct).ConfigureAwait(false);
        var key = KeyDown(hold.Combo);
        await timing.DelayAsync(duration, ct).ConfigureAwait(false);
        KeyUp(hold.Combo, key);
        ReleaseModifiers(hold.Combo.Modifiers);
        await timing.DelayAsync(profile.Settle, ct).ConfigureAwait(false);
        return ActionResult.Done($"Held {hold.Combo} for {duration.TotalSeconds:0.#} s.");
    }

    private async Task<ActionResult> WaitAsync(WaitAction wait, CancellationToken ct)
    {
        var duration = Clamp(wait.Duration, MaxWait);
        if (!wait.UntilSettled)
        {
            await timing.DelayAsync(duration, ct).ConfigureAwait(false);
            return ActionResult.Done($"Waited {duration.TotalSeconds:0.#} s.");
        }

        return await desktop.WaitForSettleAsync(duration, ct).ConfigureAwait(false)
            ? ActionResult.Done("The screen has settled.")
            : ActionResult.Done($"The screen was still changing after {duration.TotalSeconds:0.#} s.");
    }

    private async Task<ActionResult> ScreenshotAsync(ScreenshotAction shot, CancellationToken ct)
    {
        var image = await desktop.CaptureAsync(shot.Display, shot.Region, ct).ConfigureAwait(false);
        if (image is null)
        {
            return ActionResult.Failed("Couldn't capture the screen (it may be locked, or capture is paused).");
        }

        var message = image.IsFullFrame
            ? "Here is a fresh frame."
            : "Here is a sharper close-up of that area. Keep giving positions in the full frame's coordinates.";
        return ActionResult.Done(message) with { Image = image };
    }

    private async Task<ActionResult> LaunchAsync(LaunchAppAction launch, CancellationToken ct)
    {
        var names = await desktop.AppNamesAsync(ct).ConfigureAwait(false);
        var match = AppMatcher.Find(launch.Name, names, out var suggestions);
        if (match is null)
        {
            var similar = suggestions.Count > 0 ? $" Close matches: {string.Join(", ", suggestions)}." : "";
            return ActionResult.Failed($"No app named \"{launch.Name}\" in the Start menu.{similar} Try windows_search instead.");
        }

        // The rules reviewed the name the model asked for; a harmless-sounding name can still match a system tool.
        if (TargetGuard.IsSensitiveApp(match) && !TargetGuard.IsSensitiveApp(launch.Name)
            && !await AskAsync(new ReviewRequest($"Open {match}", $"{match} can change the system.", "launch-system-tool"), ct).ConfigureAwait(false))
        {
            return ActionResult.Failed($"The user said no to opening {match}.");
        }

        await desktop.LaunchAsync(match, ct).ConfigureAwait(false);
        await desktop.WaitForSettleAsync(LaunchSettle, ct).ConfigureAwait(false);
        return ActionResult.Done($"Opened {match}. It may take a moment to appear.");
    }

    private async Task<ActionResult> SearchAsync(WindowsSearchAction search, SpeedProfile profile, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(search.Query))
        {
            return ActionResult.Failed("Give something to search for.");
        }

        // Tapping Win opens Start, and typing there searches the PC.
        await PressComboAsync(new KeyCombo(KeyModifiers.Win, null, null), profile, ct).ConfigureAwait(false);
        await timing.DelayAsync(StartMenuOpen, ct).ConfigureAwait(false);
        foreach (var unit in search.Query)
        {
            input.Unicode(unit, down: true);
            input.Unicode(unit, down: false);
            await timing.DelayAsync(profile.KeyInterval, ct).ConfigureAwait(false);
        }

        await timing.DelayAsync(SearchResults, ct).ConfigureAwait(false);
        if (search.OpenTopResult)
        {
            await TapAsync(VirtualKeys.Return, profile, ct).ConfigureAwait(false);
            await timing.DelayAsync(profile.Settle, ct).ConfigureAwait(false);
            return ActionResult.Done("Searched Windows and opened the top result.");
        }

        return ActionResult.Done("Searched Windows. The results are on screen; Esc closes them.");
    }

    private async Task MovePointerAsync(ScreenPoint to, SpeedProfile profile, CancellationToken ct)
    {
        var path = PointerPath.Plan(input.Cursor, to, profile.PointerSteps);
        var step = path.Count > 1 ? profile.PointerTravel / path.Count : TimeSpan.Zero;
        foreach (var point in path)
        {
            ct.ThrowIfCancellationRequested();
            input.MoveTo(point);
            await timing.DelayAsync(step, ct).ConfigureAwait(false);
        }
    }

    private async Task PressComboAsync(KeyCombo combo, SpeedProfile profile, CancellationToken ct)
    {
        await PressModifiersAsync(combo.Modifiers, ct).ConfigureAwait(false);
        if (combo.HasKey)
        {
            var key = KeyDown(combo);
            await timing.DelayAsync(profile.ClickHold / 2, ct).ConfigureAwait(false);
            KeyUp(combo, key);
        }

        ReleaseModifiers(combo.Modifiers);
    }

    private async Task TapAsync(ushort vk, SpeedProfile profile, CancellationToken ct)
    {
        PressKey(vk);
        await timing.DelayAsync(profile.ClickHold / 2, ct).ConfigureAwait(false);
        ReleaseKey(vk);
    }

    private Task PressModifiersAsync(KeyModifiers modifiers, CancellationToken ct)
    {
        foreach (var vk in VirtualKeys.For(modifiers))
        {
            ct.ThrowIfCancellationRequested();
            PressKey(vk);
        }

        return Task.CompletedTask;
    }

    private void ReleaseModifiers(KeyModifiers modifiers)
    {
        foreach (var vk in VirtualKeys.For(modifiers).Reverse())
        {
            ReleaseKey(vk);
        }
    }

    /// <summary>Presses the combo's key (not its modifiers). Returns the virtual key held, or 0 for a character key.</summary>
    private ushort KeyDown(KeyCombo combo)
    {
        if (combo.VirtualKey is { } vk)
        {
            PressKey(vk);
            return vk;
        }

        if (combo.Character is { } c && !input.CharacterKey(c, down: true))
        {
            throw new DesktopActionException($"The current keyboard layout has no key for \"{c}\". Use type_text for characters.");
        }

        return 0;
    }

    private void KeyUp(KeyCombo combo, ushort vk)
    {
        if (vk != 0)
        {
            ReleaseKey(vk);
        }
        else if (combo.Character is { } c)
        {
            input.CharacterKey(c, down: false);
        }
    }

    private void PressKey(ushort vk)
    {
        lock (heldGate)
        {
            input.Key(vk, down: true);
            heldKeys.Add(vk);
        }
    }

    private void ReleaseKey(ushort vk)
    {
        lock (heldGate)
        {
            input.Key(vk, down: false);
            heldKeys.Remove(vk);
        }
    }

    private void Press(MouseButton button)
    {
        lock (heldGate)
        {
            input.Button(button, down: true);
            if (!heldButtons.Contains(button))
            {
                heldButtons.Add(button);
            }
        }
    }

    private void Release(MouseButton button)
    {
        lock (heldGate)
        {
            input.Button(button, down: false);
            heldButtons.Remove(button);
        }
    }

    private ActionResult? Guard(TargetInfo target, bool typing, bool allowSaraj = false) =>
        allowSaraj && target.IsSaraj ? null : TargetGuard.Check(target, blocked(), typing);

    private static TimeSpan Clamp(TimeSpan value, TimeSpan max) => value < TimeSpan.Zero ? TimeSpan.Zero : value > max ? max : value;

    private static string Where(ScreenPoint point, CoordinateMapper? mapper) => mapper?.Format(point.X, point.Y) ?? point.ToString();

    private static string FormatSnapshot(UiSnapshot snapshot, CoordinateMapper? mapper)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{snapshot.App}, window \"{snapshot.WindowTitle}\": ");
        if (snapshot.Elements.Count == 0)
        {
            return text.Append("no controls UI Automation can reach. Use the frame instead.").ToString();
        }

        text.Append(CultureInfo.InvariantCulture, $"{snapshot.Elements.Count} controls");
        if (snapshot.Total > snapshot.Elements.Count)
        {
            text.Append(CultureInfo.InvariantCulture, $" of {snapshot.Total} (the rest were left out)");
        }

        text.AppendLine(". Use ui_invoke with an id, or click at the position shown.");
        foreach (var e in snapshot.Elements)
        {
            text.Append(CultureInfo.InvariantCulture, $"{e.Id} {e.Role}");
            if (e.Name.Length > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $" \"{Trim(e.Name, 80)}\"");
            }

            if (e.IsPassword)
            {
                text.Append(" (password field)");
            }
            else if (!string.IsNullOrEmpty(e.Value))
            {
                text.Append(CultureInfo.InvariantCulture, $" value=\"{Trim(e.Value, 60)}\"");
            }

            text.Append(CultureInfo.InvariantCulture, $" at {mapper?.FormatCenter(e.Bounds) ?? "(off this display)"}");
            if (!e.Enabled)
            {
                text.Append(" disabled");
            }

            if (e.Verbs.Count > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $" [{string.Join(", ", e.Verbs.Select(v => v.ToString().ToLowerInvariant()))}]");
            }

            text.AppendLine();
        }

        return text.ToString().TrimEnd();
    }

    private static string FormatContext(DesktopContext context, CoordinateMapper? mapper)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Active app: {context.App}, window \"{context.WindowTitle}\". ");
        if (context.FocusRole is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $"Focus: {context.FocusRole}");
            text.Append(string.IsNullOrEmpty(context.FocusName) ? "" : $" \"{Trim(context.FocusName, 80)}\"");
            text.Append(context.FocusIsPassword ? " (a password field)" : "").Append(". ");
        }

        text.Append(context.SelectedText is { Length: > 0 } selected
            ? $"Selected text: \"{Trim(selected, 2000)}\". "
            : "No text selected (or the app doesn't report it). ");
        text.Append(CultureInfo.InvariantCulture, $"Pointer at {Where(context.PointerAt, mapper)}. ");
        if (context.Displays.Count > 1)
        {
            text.Append(CultureInfo.InvariantCulture, $"Displays: {string.Join("; ", context.Displays.Select((d, i) => $"{i + 1} {d}{(i + 1 == context.StreamedDisplay ? " (the one you see)" : "")}"))}.");
        }

        return text.ToString().TrimEnd();
    }

    private static string Trim(string text, int max)
    {
        var flat = text.ReplaceLineEndings(" ").Replace('"', '\'');
        return flat.Length <= max ? flat : flat[..max] + "…";
    }
}
