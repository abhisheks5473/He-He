using System.Collections.Concurrent;
using Saraj.Core.Actions;
using Saraj.Core.Agent;
using Saraj.Core.Capture;
using Saraj.Core.Logging;
using Saraj.Core.Overlay;
using Saraj.Core.Safety;
using Saraj.Core.Settings;
using Saraj.Platform.Capture;
using Saraj.Platform.Input;

namespace Saraj.App.Agent;

/// <summary>
/// Runs the model's tool calls on the PC, one at a time, for either provider. Keeps the geometry of the frame the
/// model last saw for mapping positions. Every action passes the safety rules (with a review pause where they ask
/// for one) and waits while you have the mouse or keyboard. Stop, Esc twice, the launch shortcut, closing the panel,
/// locking Windows or the session ending stop everything at once and release any key or button Saraj holds.
/// </summary>
internal sealed class ActionRunner : IDisposable
{
    private readonly Func<SarajSettings> settings;
    private readonly ScreenStreamer streamer;
    private readonly WindowsDesktop desktop;
    private readonly ActionExecutor executor;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> running = new();
    private readonly System.Diagnostics.Stopwatch clock;
    private readonly DeleteLimiter deletes = new();

    /// <summary>Live actions and looks take turns, so each starts from the screen the one before left.</summary>
    private readonly SemaphoreSlim liveTurn = new(1, 1);

    /// <summary>Goes up after every live action that went through: a call planned before then may have an out-of-date aim.</summary>
    private int screenVersion;
    private CancellationTokenSource stopAll = new();
    private CancellationTokenSource pauseNow = new();
    private FrameGeometry? frame;
    private string? stopReason;
    private readonly OverlayBoard board;
    private readonly Saraj.Core.Memory.MemoryBook memory;
    private volatile bool teach;

    /// <param name="secondCheck">The optional tier-2 check, or null when it's off or there's no Anthropic key.</param>
    /// <param name="recentWords">What you said and typed lately, for the second check.</param>
    public ActionRunner(Func<SarajSettings> settings, ScreenStreamer streamer, System.Diagnostics.Stopwatch clock, Func<ISecondCheck?> secondCheck, Func<string> recentWords, OverlayBoard board, Saraj.Core.Memory.MemoryBook memory)
    {
        this.settings = settings;
        this.board = board;
        this.streamer = streamer;
        this.clock = clock;
        this.memory = memory;
        desktop = new WindowsDesktop(streamer, () => settings().Actions.HandOffCommand);
        Arbiter = new InputArbiter(() => settings().Actions.AutoResume ? AutoResumeAfter : null, () => clock.Elapsed);
        Arbiter.Changed += OnPauseChanged;
        Arbiter.StopRequested += (_, why) => StopAll(why);
        executor = new ActionExecutor(
            new SendInputSink(),
            desktop,
            RealActionTiming.Instance,
            () => SpeedProfile.For(settings().Actions.Speed),
            () => BlockList.From(settings().Capture),
            new SecondCheckGate(Reviews, secondCheck, recentWords),
            deletes,
            () => clock.Elapsed,
            () => teach);
    }

    /// <summary>Teach mode: Saraj points and explains, you click. Set by the model (set_mode) when you ask.</summary>
    public bool Teach => teach;

    /// <summary>How long you must leave the mouse and keyboard alone before Saraj resumes by itself (when that's on).</summary>
    public static readonly TimeSpan AutoResumeAfter = TimeSpan.FromSeconds(3);

    /// <summary>The longest wait for the screen to stop changing after an action, before its fresh frame is taken.</summary>
    private static readonly TimeSpan SettleLimit = TimeSpan.FromSeconds(1.2);

    /// <summary>No new picture for this long means the screen has settled (Windows' own animations take about 150 ms).</summary>
    private static readonly TimeSpan StillFor = TimeSpan.FromMilliseconds(200);

    /// <summary>The model called task_done: the task is over, or waits for the user.</summary>
    public event EventHandler<TaskOutcome>? TaskDone;

    /// <summary>Who has the mouse and keyboard: pauses on your input, resumes on Continue.</summary>
    public InputArbiter Arbiter { get; }

    /// <summary>The action waiting for your approval, if any.</summary>
    public ReviewCoordinator Reviews { get; } = new();

    /// <summary>A short status line while acting ("Typing…"), or a refusal the user should see.</summary>
    public event EventHandler<(string Text, bool IsProblem)>? Activity;

    /// <summary>The model asked for the text chat window, with an optional topic.</summary>
    public event EventHandler<string?>? TextChatRequested;

    public bool Enabled => settings().Actions.Enabled;

    /// <summary>The full frame the model saw last; positions it gives refer to this.</summary>
    public void NoteFrame(FrameGeometry geometry) => frame = geometry;

    /// <summary>A screenshot to send with a typed question to the turn-based provider; remembered for its positions.</summary>
    public async Task<byte[]?> ScreenshotForTurnAsync(CancellationToken cancellationToken)
    {
        var shot = await streamer.CaptureNowAsync(null, null, cancellationToken).ConfigureAwait(false);
        if (shot is not null)
        {
            frame = shot.Geometry;
        }

        return shot?.Jpeg;
    }

    /// <summary>
    /// Runs one live tool call and returns the result to send back. Actions and looks run one at a time, in order.
    /// After each action that went through, Saraj waits for the screen to settle and sends a fresh frame before the
    /// result, so the model's next step starts from what the screen shows now. A click or drag the model planned before
    /// the previous step changed the screen is refused (or, for a named click, must still find its control), since its
    /// position came from an older picture. Screenshots go out as frames; a close-up is followed by a full frame.
    /// </summary>
    public async Task<ToolResult> RunLiveAsync(ToolCall call, Action<byte[]> sendFrame)
    {
        var space = settings().Actions.LiveCoordinates;
        if (!ToolCatalog.Acting.Contains(call.Name) && !ToolCatalog.Looking.Contains(call.Name))
        {
            // Drawing, memory and task_done need no turn: they run at once, even while an action is under way.
            var (_, quick) = await RunAsync(call, space, false, stopAll.Token).ConfigureAwait(false);
            return Reply(call, quick.Ok, quick.Message, call.Name == "task_done" ? ToolResultTiming.Silent : ToolResultTiming.WhenIdle);
        }

        var stop = stopAll.Token;
        var plannedOn = Volatile.Read(ref screenVersion);

        // From the moment an action is asked for until its result's frame is out, the regular stream holds off, so
        // that frame gets the one-a-second slot without waiting.
        var hold = ToolCatalog.Acting.Contains(call.Name) ? streamer.Hold() : null;
        try
        {
            await liveTurn.WaitAsync(stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            hold?.Dispose();
            return Reply(call, false, $"Not done: the user stopped Saraj ({stopReason ?? "Stop"}).", ToolResultTiming.WhenIdle);
        }

        try
        {
            var stale = plannedOn != Volatile.Read(ref screenVersion);
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var (action, result) = await RunAsync(call, space, stale, stop).ConfigureAwait(false);
            var acted = System.Diagnostics.Stopwatch.GetElapsedTime(started);
            var message = result.Message;
            if (result.Image is { } image)
            {
                sendFrame(image.Jpeg);
                streamer.NoteFrameSent();
                if (!image.IsFullFrame && await SendFreshFrameAsync(settle: false, stop).ConfigureAwait(false))
                {
                    message += " A full frame followed the close-up: positions are still on the full frame.";
                }
            }
            else if (action is not null && ActionExecutor.IsInput(action) && result.Ok && !stop.IsCancellationRequested)
            {
                var framed = System.Diagnostics.Stopwatch.GetTimestamp();
                var (frame, settled) = await SendSettledFrameAsync(stop).ConfigureAwait(false);
                if (frame)
                {
                    message += " A fresh frame showing the screen after this step was just sent: use it for your next step.";
                }

                Interlocked.Increment(ref screenVersion);
                Log.Info($"Step timing: {call.Name} {acted.TotalMilliseconds:0} ms, screen settled in {settled.TotalMilliseconds:0} ms, " +
                    $"frame {(frame ? "sent" : "not sent")} {System.Diagnostics.Stopwatch.GetElapsedTime(framed).TotalMilliseconds:0} ms after the action.");
            }

            // Silent: a tool result carries no frames, so the step turn that follows (TaskLoop) is what prompts the
            // model, bringing the fresh frame with it.
            return Reply(call, result.Ok, message, ToolResultTiming.Silent);
        }
        finally
        {
            hold?.Dispose();
            liveTurn.Release();
        }
    }

    /// <summary>After an action: waits for the screen to settle, then sends its frame. Never throws.</summary>
    private async Task<(bool Sent, TimeSpan Settled)> SendSettledFrameAsync(CancellationToken cancellationToken)
    {
        try
        {
            var (frame, settled) = await streamer.SendSettledAsync(StillFor, SettleLimit, cancellationToken).ConfigureAwait(false);
            return (frame is not null, settled);
        }
        catch (OperationCanceledException)
        {
            return (false, TimeSpan.Zero);
        }
        catch (Exception ex)
        {
            Log.Warn($"Couldn't send a fresh frame: {ex.Message}");
            return (false, TimeSpan.Zero);
        }
    }

    /// <summary>
    /// Sends a fresh full frame of the streamed display now (keeping to one a second), after the screen settles when
    /// <paramref name="settle"/> is set. False when no frame could be sent (paused, locked, capture failed).
    /// </summary>
    public async Task<bool> SendFreshFrameAsync(bool settle, CancellationToken cancellationToken)
    {
        try
        {
            if (settle)
            {
                await desktop.WaitForSettleAsync(SettleLimit, cancellationToken).ConfigureAwait(false);
            }

            return await streamer.SendNowAsync(cancellationToken).ConfigureAwait(false) is not null;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn($"Couldn't send a fresh frame: {ex.Message}");
            return false;
        }
    }

    private static ToolResult Reply(ToolCall call, bool ok, string message, ToolResultTiming timing) =>
        new(call.Id, call.Name, new Dictionary<string, object?> { ["ok"] = ok, ["result"] = message }, timing);

    /// <summary>
    /// Runs a turn's tool calls in order and stops at the first that fails; the rest are reported as not run. If the
    /// batch didn't end with a screenshot, one is added to the last result so the model sees what happened.
    /// </summary>
    public async Task<IReadOnlyList<TurnToolResult>> RunTurnAsync(IReadOnlyList<ToolCall> calls, CancellationToken cancellationToken)
    {
        var results = new List<TurnToolResult>();
        var failed = false;
        foreach (var call in calls)
        {
            if (failed || cancellationToken.IsCancellationRequested)
            {
                results.Add(new TurnToolResult(call.Id, call.Toolset, false, failed ? Providers.Claude.ClaudeTurnOptions.NotExecuted : "Not executed: the user stopped Saraj."));
                continue;
            }

            var (_, result) = await RunAsync(call, CoordinateSpace.FramePixels, false, stopAll.Token).ConfigureAwait(false);
            results.Add(new TurnToolResult(call.Id, call.Toolset, result.Ok, result.Message, result.Image?.Jpeg));
            failed = !result.Ok;
        }

        if (results.Count > 0 && results[^1].ImageJpeg is null && !cancellationToken.IsCancellationRequested)
        {
            var shot = await ScreenshotForTurnAsync(cancellationToken).ConfigureAwait(false);
            if (shot is not null)
            {
                results[^1] = results[^1] with { ImageJpeg = shot, Text = results[^1].Text + " (A screenshot taken just now is attached.)" };
            }
        }

        return results;
    }

    /// <summary>The provider cancelled these calls (the user changed their mind mid-reply).</summary>
    public void Cancel(IEnumerable<string> ids)
    {
        foreach (var id in ids)
        {
            if (running.TryGetValue(id, out var cts))
            {
                cts.Cancel();
            }
        }
    }

    /// <summary>Stops whatever is running, queued or waiting for review, and releases held keys and buttons.</summary>
    public void StopAll(string why)
    {
        // The old source isn't disposed: an action starting at this moment may still be reading its token.
        var old = Interlocked.Exchange(ref stopAll, new CancellationTokenSource());
        if (!running.IsEmpty || Arbiter.Paused != PauseReason.None)
        {
            Log.Info($"Actions stopped: {why}");
            stopReason = why;
        }

        old.Cancel();
        Reviews.Decline("by stopping");
        executor.ReleaseAll();
        Arbiter.Continue(); // nothing is left to resume; the next task starts unpaused
        Arbiter.TaskEnded();
    }

    /// <summary>A new session: the delete limiter starts afresh.</summary>
    public void NewSession()
    {
        deletes.Reset();
        Arbiter.TaskEnded();
    }

    private void OnPauseChanged(object? sender, PauseReason reason)
    {
        if (reason == PauseReason.None)
        {
            Activity?.Invoke(this, ("Continuing…", false));
            return;
        }

        // Your input wins: stop the action in progress at once and let go of anything held.
        Interlocked.Exchange(ref pauseNow, new CancellationTokenSource()).Cancel();
        executor.ReleaseAll();
        Log.Info($"Actions paused: {reason}.");
        Activity?.Invoke(this, (reason == PauseReason.YourVoice
            ? "Paused while you talk."
            : "Paused: you took over. Press Continue (or Enter) when you want Saraj to carry on.", false));
    }

    public void Dispose()
    {
        stopAll.Cancel();
        stopAll.Dispose();
        liveTurn.Dispose();
        executor.Dispose();
        desktop.Dispose();
    }

    /// <param name="stale">The screen changed after the model planned this call: a position in it may be out of date.</param>
    /// <param name="stop">The stop token from when the call arrived, so a call queued before a stop never runs after it.</param>
    private async Task<(AgentAction? Action, ActionResult Result)> RunAsync(ToolCall call, CoordinateSpace space, bool stale, CancellationToken stop)
    {
        var mapper = frame is { } f ? new CoordinateMapper(f, space) : null;
        AgentAction action;
        try
        {
            action = ToolCallParser.Parse(call, mapper);
        }
        catch (ToolArgumentException ex)
        {
            Log.Info($"Tool call {call.Name} refused: {ex.Message}");
            return (null, ActionResult.Failed(ex.Message));
        }

        if (Draw(action) is { } drawn)
        {
            return (action, drawn);
        }

        if (!Enabled && ActionExecutor.IsInput(action))
        {
            return (action, ActionResult.Failed("Actions are turned off in Saraj's settings, so you can look, point and draw but not click or type. Tell the user they can turn actions on in Settings → Actions, or guide them with point_to."));
        }

        if (stale)
        {
            switch (action)
            {
                case ClickAction { At: not null, Target: not null } named:
                    action = named with { MustMatchTarget = true };
                    break;
                case ClickAction { At: not null } or MoveAction or DragAction:
                    Log.Info($"Tool call {call.Name} refused: planned before the previous step changed the screen.");
                    return (action, ActionResult.Failed("Not done: you planned this before your previous step changed the screen, so the position may be out of date. Look at the fresh frame and aim again, one click per step, giving target (the control's label)."));
            }
        }

        try
        {
            // While you have the mouse or keyboard, actions wait here.
            await Arbiter.WaitUntilRunningAsync(stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return (action, ActionResult.Failed($"Not done: the user stopped Saraj ({stopReason ?? "Stop"})."));
        }

        var pause = pauseNow.Token;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop, pause);
        running[call.Id] = cts;
        using var acting = Arbiter.Acting();
        try
        {
            if (Status(action) is { } doing)
            {
                Activity?.Invoke(this, (doing, false));
            }

            // With "keep focus" on, the keyboard goes back to Saraj's panel after acting if you were typing there.
            var (before, sarajHadFocus) = Saraj.Platform.Windowing.WindowList.Foreground();
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var result = await executor.RunAsync(action, mapper, cts.Token).ConfigureAwait(false);
            if (sarajHadFocus && settings().Actions.KeepFocus && ActionExecutor.IsInput(action))
            {
                Saraj.Platform.Windowing.WindowTools.TakeFocus(before);
            }

            if (!result.Ok && pause.IsCancellationRequested && !stop.IsCancellationRequested)
            {
                result = ActionResult.Failed("Paused part-way: the user took over the mouse or keyboard, so this step may be incomplete. Wait; Saraj carries on when they say so, and further actions wait until then.");
            }
            else if (!result.Ok && stop.IsCancellationRequested)
            {
                result = ActionResult.Failed($"Stopped by the user ({stopReason ?? "Stop"}). Don't continue the task unless they ask.");
            }

            Log.Info($"Action {call.Name} took {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms ({(result.Ok ? "done" : "not done")}).");
            if (result.Notice is { } notice)
            {
                Activity?.Invoke(this, (notice, true));
            }

            if (result.Image is { IsFullFrame: true } image)
            {
                frame = image.Geometry;
            }

            return (action, result);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Anything unexpected from Windows or UI Automation: report it to the model instead of ending the session.
            Log.Error($"Action {call.Name} failed unexpectedly.", ex);
            executor.ReleaseAll();
            return (action, ActionResult.Failed("Saraj hit an error doing that. Try another way."));
        }
        finally
        {
            running.TryRemove(call.Id, out _);
        }
    }

    /// <summary>Drawing, restyling, clearing and switching modes need no input, so they run at once (even when paused).</summary>
    private ActionResult? Draw(AgentAction action)
    {
        switch (action)
        {
            case DrawAction draw:
                var id = board.Add(draw.Item);
                Log.Info($"Drew {id} ({draw.Item.Kind}).");
                return ActionResult.Done($"Drew {id} ({draw.Item.Kind}). Clear it with clear_drawing when it's done its job; the user can also close it with its X.");
            case RestyleAction restyle:
                return board.Restyle(restyle) ? ActionResult.Done($"Restyled {restyle.Id}.") : ActionResult.Failed($"There's no drawing {restyle.Id} on screen.");
            case ClearAction { Id: null }:
                var count = board.Clear();
                return ActionResult.Done(count == 0 ? "There were no drawings." : $"Cleared {count} drawing{(count == 1 ? "" : "s")}.");
            case ClearAction clear:
                return board.Remove(clear.Id!) ? ActionResult.Done($"Cleared {clear.Id}.") : ActionResult.Done($"{clear.Id} was already gone (the user may have closed it).");
            case RememberAction remember:
                var (ok, said) = memory.Remember(remember.Text, DateTimeOffset.Now);
                Log.Info(ok ? "Remembered something you asked Saraj to keep." : "Memory refused an entry.");
                return ok ? ActionResult.Done(said) : ActionResult.Failed(said);
            case ForgetAction forget:
                var gone = memory.Forget(forget.What);
                Log.Info($"Forgot {gone.Count} memory entries.");
                return gone.Count > 0
                    ? ActionResult.Done($"Forgot {string.Join(", ", gone.Select(g => g.Id))}.")
                    : ActionResult.Failed("Nothing in memory matches that. The ids are in your instructions (m1, m2…).");
            case OpenTextChatAction chat:
                TextChatRequested?.Invoke(this, chat.Topic);
                return ActionResult.Done("Opened the text chat window.");
            case TaskDoneAction done:
                Log.Info($"The model ended the task ({done.Outcome}).");
                TaskDone?.Invoke(this, done.Outcome);
                return ActionResult.Done("Noted. Saraj won't remind you to carry on until you act again.");
            case SetModeAction mode:
                teach = mode.Teach;
                Log.Info(mode.Teach ? "Teach mode on." : "Do mode on.");
                Activity?.Invoke(this, (mode.Teach ? "Teach mode: Saraj points and explains; you do the clicking." : "Saraj can act again (do mode).", false));
                return ActionResult.Done(mode.Teach ? "Teach mode is on: point and explain; the user clicks." : "Do mode is on: you may act again.");
            default:
                return null;
        }
    }

    private static string? Status(AgentAction action) => action switch
    {
        ClickAction => "Clicking…",
        MoveAction => "Moving the pointer…",
        DragAction => "Dragging…",
        ScrollAction => "Scrolling…",
        ZoomAction => "Zooming…",
        TypeTextAction => "Typing…",
        PasteTextAction => "Pasting…",
        KeyAction key => $"Pressing {key.Combo}…",
        HoldKeyAction hold => $"Holding {hold.Combo}…",
        WaitAction => "Waiting for the screen…",
        ScreenshotAction { Region: not null } => "Taking a closer look…",
        ScreenshotAction => "Looking at the screen…",
        LaunchAppAction launch => $"Opening {launch.Name}…",
        OpenSettingsPageAction => "Opening Settings…",
        WindowsSearchAction => "Searching Windows…",
        SwitchDesktopAction => "Switching desktops…",
        SwitchDisplayAction => "Switching displays…",
        UiSnapshotAction => "Reading the window's controls…",
        UiInvokeAction => "Using a control…",
        GetContextAction => "Checking what's active…",
        _ => null,
    };
}
