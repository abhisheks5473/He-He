using Saraj.Core.Actions;
using Saraj.Core.Capture;
using Saraj.Core.Layout;
using Saraj.Core.Safety;

namespace Saraj.Core.Tests.Actions;

/// <summary>Records every input event as text, in order, into a log shared with the fake desktop.</summary>
internal sealed class FakeInput(List<string> log) : IInputSink
{
    public ScreenPoint Cursor { get; set; } = new(0, 0);

    /// <summary>Characters the fake keyboard layout has no key for.</summary>
    public HashSet<char> Missing { get; } = [];

    public void MoveTo(ScreenPoint point)
    {
        Cursor = point;
        log.Add($"move {point}");
    }

    public void Button(MouseButton button, bool down) => log.Add($"{(down ? "down" : "up")} {button}");

    public void Wheel(int delta, bool horizontal) => log.Add($"wheel {delta}{(horizontal ? " h" : "")}");

    public void Key(ushort virtualKey, bool down) => log.Add($"key {(down ? "down" : "up")} {Name(virtualKey)}");

    public bool CharacterKey(char character, bool down)
    {
        if (Missing.Contains(character))
        {
            return false;
        }

        log.Add($"char {(down ? "down" : "up")} {character}");
        return true;
    }

    public void Unicode(char unit, bool down)
    {
        if (down)
        {
            log.Add($"u {unit}");
        }
    }

    public static string Name(ushort vk) => vk switch
    {
        VirtualKeys.Control => "ctrl",
        VirtualKeys.Shift => "shift",
        VirtualKeys.Menu => "alt",
        VirtualKeys.LeftWin => "win",
        VirtualKeys.Return => "enter",
        VirtualKeys.Tab => "tab",
        VirtualKeys.Left => "left",
        VirtualKeys.Right => "right",
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        _ => $"0x{vk:X2}",
    };
}

/// <summary>Delays are logged, not waited. Can cancel a token at the n-th delay to stop an action part-way.</summary>
internal sealed class FakeTiming : IActionTiming
{
    public List<TimeSpan> Delays { get; } = [];

    public CancellationTokenSource? CancelAt { get; set; }

    public int CancelAtDelay { get; set; } = -1;

    public TimeSpan Total => Delays.Aggregate(TimeSpan.Zero, (a, b) => a + b);

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        Delays.Add(delay);
        if (Delays.Count == CancelAtDelay)
        {
            CancelAt?.Cancel();
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}

internal sealed class FakeDesktop(List<string> log) : IDesktopServices
{
    public TargetInfo Target { get; set; } = new(@"C:\Windows\notepad.exe", "Untitled - Notepad", false, false, false);

    public Func<ScreenPoint, TargetInfo>? TargetAt { get; set; }

    public List<string> Apps { get; } = ["Notepad", "Notepad++", "Microsoft Edge", "Settings", "Sound Settings", "Calculator", "Word", "WordPad", "Windows PowerShell", "Terminal"];

    public UiSnapshot Snapshot { get; set; } = new("Notepad", "Untitled - Notepad", [], 0);

    public bool Settles { get; set; } = true;

    /// <summary>What UI Automation "finds" for a named click.</summary>
    public List<UiElement> Named { get; } = [];

    public TargetInfo AtPoint(ScreenPoint point) => TargetAt?.Invoke(point) ?? Target;

    public Task<IReadOnlyList<UiElement>> FindNamedAsync(string label, ScreenPoint near, CancellationToken cancellationToken)
    {
        log.Add($"find named near {near.X},{near.Y}");
        return Task.FromResult<IReadOnlyList<UiElement>>(Named);
    }

    public TargetInfo FocusForKeys()
    {
        log.Add("focus for keys");
        return Target;
    }

    public TargetInfo ElementTarget(string elementId) => Target;

    public Task<IAsyncDisposable> PutOnClipboardAsync(string text, CancellationToken cancellationToken)
    {
        log.Add($"clipboard set ({text.Length})");
        return Task.FromResult<IAsyncDisposable>(new Restore(log));
    }

    public Task<bool> WaitForSettleAsync(TimeSpan limit, CancellationToken cancellationToken)
    {
        log.Add($"settle {limit.TotalSeconds:0.#}");
        return Task.FromResult(Settles);
    }

    public Task<CapturedImage?> CaptureAsync(int? display, PixelRect? region, CancellationToken cancellationToken)
    {
        log.Add(region is { } r ? $"capture region {r.Left},{r.Top},{r.Width}x{r.Height}" : $"capture display {display?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "current"}");
        var geometry = new FrameGeometry(region ?? new PixelRect(0, 0, 2000, 1000), 1000, 500);
        return Task.FromResult<CapturedImage?>(new CapturedImage([1, 2, 3], geometry, region is null));
    }

    public string SwitchDisplay(int display)
    {
        log.Add($"switch display {display}");
        return $"Display {display}";
    }

    public Task<IReadOnlyList<string>> AppNamesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>(Apps);

    public Task LaunchAsync(string appName, CancellationToken cancellationToken)
    {
        log.Add($"launch {appName}");
        return Task.CompletedTask;
    }

    public Task<UiSnapshot> SnapshotAsync(CancellationToken cancellationToken) => Task.FromResult(Snapshot);

    public Task<string> InvokeAsync(string elementId, UiVerb verb, string? value, CancellationToken cancellationToken)
    {
        log.Add($"invoke {elementId} {verb}");
        return Task.FromResult($"{verb} done on {elementId}.");
    }

    public Task<DesktopContext> ContextAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new DesktopContext("Notepad", "notes.txt - Notepad", "edit", "Text editor", false, "hello", new ScreenPoint(1000, 500), ["Display 1", "Display 2"], 1));

    public Task StartHandOffAsync(string task, CancellationToken cancellationToken)
    {
        log.Add($"hand off ({task.Length})");
        return Task.CompletedTask;
    }

    private sealed class Restore(List<string> log) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            log.Add("clipboard restored");
            return ValueTask.CompletedTask;
        }
    }
}

internal sealed class Rig
{
    public Rig(SpeedProfile? profile = null, BlockList? blocked = null, bool withReview = true)
    {
        Input = new FakeInput(Log);
        Desktop = new FakeDesktop(Log);
        Executor = new ActionExecutor(Input, Desktop, Timing, () => profile ?? Instant, () => blocked ?? BlockList.Empty,
            withReview ? Review : null, Deletes, () => Now);
    }

    public FakeReview Review { get; } = new();

    public DeleteLimiter Deletes { get; } = new();

    /// <summary>The delete limiter's clock.</summary>
    public TimeSpan Now { get; set; }

    /// <summary>A profile with one-step pointer moves, so event lists stay short.</summary>
    public static SpeedProfile Instant { get; } = SpeedProfile.Fast with { PointerSteps = 0 };

    /// <summary>A 2000×1000 display at the origin, seen as a 1000×500 frame.</summary>
    public static CoordinateMapper Grid { get; } = new(new FrameGeometry(new PixelRect(0, 0, 2000, 1000), 1000, 500), CoordinateSpace.Grid1000);

    public List<string> Log { get; } = [];

    public FakeInput Input { get; }

    public FakeDesktop Desktop { get; }

    public FakeTiming Timing { get; } = new();

    public ActionExecutor Executor { get; }

    /// <summary>Input events only (no desktop service lines).</summary>
    public List<string> InputEvents => Log.Where(l => l.StartsWith("move", StringComparison.Ordinal) || l.StartsWith("down", StringComparison.Ordinal)
        || l.StartsWith("up", StringComparison.Ordinal) || l.StartsWith("key", StringComparison.Ordinal) || l.StartsWith("u ", StringComparison.Ordinal)
        || l.StartsWith("char", StringComparison.Ordinal) || l.StartsWith("wheel", StringComparison.Ordinal)).ToList();

    public Task<ActionResult> Run(AgentAction action, CancellationToken cancellationToken = default) =>
        Executor.RunAsync(action, Grid, cancellationToken);
}

/// <summary>Answers review requests from a queue (yes when it's empty) and records what was asked.</summary>
internal sealed class FakeReview : IReviewGate
{
    public List<ReviewRequest> Asked { get; } = [];

    public Queue<bool> Answers { get; } = new();

    public Task<bool> RequestAsync(ReviewRequest request, CancellationToken cancellationToken)
    {
        Asked.Add(request);
        return Task.FromResult(Answers.Count == 0 || Answers.Dequeue());
    }
}
