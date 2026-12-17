using System.Collections.Concurrent;
using Saraj.Core.Actions;
using Saraj.Core.Agent;
using Saraj.Core.Capture;
using Saraj.Core.Logging;
using Saraj.Core.Settings;
using Saraj.Platform.Capture;
using Saraj.Platform.Input;

namespace Saraj.App.Agent;

/// <summary>
/// Runs the model's tool calls on the PC, one at a time, for either provider. Keeps the geometry of the frame the
/// model last saw for mapping positions, and can stop everything at once (panel closed, Windows locked, you talked
/// over Saraj, the session ended), releasing any key or button it holds.
/// </summary>
internal sealed class ActionRunner : IDisposable
{
    private readonly Func<SarajSettings> settings;
    private readonly ScreenStreamer streamer;
    private readonly WindowsDesktop desktop;
    private readonly ActionExecutor executor;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> running = new();
    private CancellationTokenSource stopAll = new();
    private FrameGeometry? frame;

    public ActionRunner(Func<SarajSettings> settings, ScreenStreamer streamer)
    {
        this.settings = settings;
        this.streamer = streamer;
        desktop = new WindowsDesktop(streamer);
        executor = new ActionExecutor(
            new SendInputSink(),
            desktop,
            RealActionTiming.Instance,
            () => SpeedProfile.For(settings().Actions.Speed),
            () => BlockList.From(settings().Capture));
    }

    /// <summary>A short status line while acting ("Typing…"), or a refusal the user should see.</summary>
    public event EventHandler<(string Text, bool IsProblem)>? Activity;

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

    /// <summary>Runs one live tool call and returns the result to send back. Screenshots go out as frames first.</summary>
    public async Task<ToolResult> RunLiveAsync(ToolCall call, Action<byte[]> sendFrame)
    {
        var result = await RunAsync(call, settings().Actions.LiveCoordinates).ConfigureAwait(false);
        if (result.Image is { } image)
        {
            sendFrame(image.Jpeg);
        }

        return new ToolResult(
            call.Id,
            call.Name,
            new Dictionary<string, object?> { ["ok"] = result.Ok, ["result"] = result.Message },
            ToolResultTiming.WhenIdle);
    }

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

            var result = await RunAsync(call, CoordinateSpace.FramePixels).ConfigureAwait(false);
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

    /// <summary>Stops whatever is running or queued and releases held keys and buttons.</summary>
    public void StopAll(string why)
    {
        // The old source isn't disposed: an action starting at this moment may still be reading its token.
        var old = Interlocked.Exchange(ref stopAll, new CancellationTokenSource());
        if (!running.IsEmpty)
        {
            Log.Info($"Actions stopped: {why}");
        }

        old.Cancel();
        executor.ReleaseAll();
    }

    public void Dispose()
    {
        stopAll.Cancel();
        stopAll.Dispose();
        executor.Dispose();
        desktop.Dispose();
    }

    private async Task<ActionResult> RunAsync(ToolCall call, CoordinateSpace space)
    {
        if (!Enabled)
        {
            return ActionResult.Failed("Actions are turned off in Saraj's settings. Tell the user they can turn them on in Settings → Actions.");
        }

        var mapper = frame is { } f ? new CoordinateMapper(f, space) : null;
        AgentAction action;
        try
        {
            action = ToolCallParser.Parse(call, mapper);
        }
        catch (ToolArgumentException ex)
        {
            Log.Info($"Tool call {call.Name} refused: {ex.Message}");
            return ActionResult.Failed(ex.Message);
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stopAll.Token);
        running[call.Id] = cts;
        try
        {
            if (Status(action) is { } doing)
            {
                Activity?.Invoke(this, (doing, false));
            }

            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var result = await executor.RunAsync(action, mapper, cts.Token).ConfigureAwait(false);
            Log.Info($"Action {call.Name} took {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms ({(result.Ok ? "done" : "not done")}).");
            if (result.Notice is { } notice)
            {
                Activity?.Invoke(this, (notice, true));
            }

            if (result.Image is { IsFullFrame: true } image)
            {
                frame = image.Geometry;
            }

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Anything unexpected from Windows or UI Automation: report it to the model instead of ending the session.
            Log.Error($"Action {call.Name} failed unexpectedly.", ex);
            executor.ReleaseAll();
            return ActionResult.Failed("Saraj hit an error doing that. Try another way.");
        }
        finally
        {
            running.TryRemove(call.Id, out _);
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
        WindowsSearchAction => "Searching Windows…",
        SwitchDesktopAction => "Switching desktops…",
        SwitchDisplayAction => "Switching displays…",
        UiSnapshotAction => "Reading the window's controls…",
        UiInvokeAction => "Using a control…",
        GetContextAction => "Checking what's active…",
        _ => null,
    };
}
