namespace Saraj.Core.Safety;

/// <summary>
/// Slows, then stops, repeated deleting: after <see cref="ReviewAfter"/> deletes within a minute each one needs your
/// approval, and after <see cref="BlockAfter"/> in a session deleting is blocked until the session ends.
/// </summary>
public sealed class DeleteLimiter
{
    public const int ReviewAfter = 3;
    public const int BlockAfter = 10;

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Queue<TimeSpan> recent = new();
    private readonly Lock gate = new();
    private int total;

    public int Total
    {
        get
        {
            lock (gate)
            {
                return total;
            }
        }
    }

    /// <summary>What the next delete needs, at time <paramref name="now"/> (time since any fixed start).</summary>
    public VerdictKind Next(TimeSpan now)
    {
        lock (gate)
        {
            Trim(now);
            return total >= BlockAfter ? VerdictKind.Block : recent.Count >= ReviewAfter ? VerdictKind.Review : VerdictKind.Allow;
        }
    }

    /// <summary>A delete was carried out.</summary>
    public void Record(TimeSpan now)
    {
        lock (gate)
        {
            Trim(now);
            recent.Enqueue(now);
            total++;
        }
    }

    /// <summary>A new session starts with a clean slate.</summary>
    public void Reset()
    {
        lock (gate)
        {
            recent.Clear();
            total = 0;
        }
    }

    private void Trim(TimeSpan now)
    {
        while (recent.Count > 0 && now - recent.Peek() >= Window)
        {
            recent.Dequeue();
        }
    }
}

/// <summary>Two presses of Esc within a second (yours, not Saraj's) mean stop.</summary>
public sealed class EscEscDetector
{
    public static readonly TimeSpan Gap = TimeSpan.FromSeconds(1);

    private TimeSpan? last;

    /// <summary>You pressed Esc at <paramref name="now"/>. True when it's the second within the gap.</summary>
    public bool Press(TimeSpan now)
    {
        if (last is { } previous && now - previous <= Gap && now >= previous)
        {
            last = null;
            return true;
        }

        last = now;
        return false;
    }

    /// <summary>Any other key between the two presses breaks the pair.</summary>
    public void OtherKey() => last = null;
}

/// <summary>Why Saraj isn't acting right now.</summary>
public enum PauseReason
{
    None,

    /// <summary>You used the mouse or keyboard.</summary>
    YourInput,

    /// <summary>You started talking.</summary>
    YourVoice,
}

/// <summary>
/// Who has the mouse and keyboard. Your input wins: the moment you move the mouse, click or type while Saraj is
/// acting, it pauses, lets go of anything it holds, and waits. Continue (or Enter, or saying so) resumes; Saraj can
/// also resume by itself after you've been idle for a while, if you turn that on. Talking pauses it too, and it
/// resumes shortly after you stop unless you said to stop. Stop (or Esc twice, or the launch shortcut) ends the task.
/// All times are offsets from any fixed start, so the state machine can be tested without waiting.
/// </summary>
public sealed class InputArbiter
{
    /// <summary>A task carries on between actions while the model plans the next step; input this soon after an action still pauses it.</summary>
    public static readonly TimeSpan TaskLinger = TimeSpan.FromSeconds(4);

    /// <summary>How long after you stop talking Saraj picks up again.</summary>
    public static readonly TimeSpan ResumeAfterVoice = TimeSpan.FromSeconds(1.5);

    private readonly Lock gate = new();
    private readonly Func<TimeSpan?> autoResumeAfter;
    private readonly Func<TimeSpan> clock;
    private readonly EscEscDetector escEsc = new();
    private TaskCompletionSource running = NewRunning(completed: true);
    private TimeSpan lastInput;
    private TimeSpan? voiceEndedAt;
    private int busy;
    private TimeSpan? lastActed;

    /// <param name="autoResumeAfter">Idle time after which Saraj resumes by itself; null to wait for Continue.</param>
    /// <param name="clock">The same time base the other calls use (a running stopwatch when null).</param>
    public InputArbiter(Func<TimeSpan?> autoResumeAfter, Func<TimeSpan>? clock = null)
    {
        this.autoResumeAfter = autoResumeAfter;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        this.clock = clock ?? (() => watch.Elapsed);
    }

    /// <summary>Raised when Saraj pauses (with the reason) or resumes (<see cref="PauseReason.None"/>).</summary>
    public event EventHandler<PauseReason>? Changed;

    /// <summary>Raised for Stop, Esc Esc or the launch shortcut: the task in progress should end.</summary>
    public event EventHandler<string>? StopRequested;

    public PauseReason Paused { get; private set; }

    /// <summary>True while an action is running or queued.</summary>
    public bool IsBusy => Volatile.Read(ref busy) > 0;

    /// <summary>True while acting, or within <see cref="TaskLinger"/> of the last action.</summary>
    public bool InTask(TimeSpan now)
    {
        lock (gate)
        {
            return IsBusy || (lastActed is { } last && now - last < TaskLinger);
        }
    }

    /// <summary>The task is over (the model answered, or the session ended): input no longer pauses anything.</summary>
    public void TaskEnded()
    {
        lock (gate)
        {
            lastActed = null;
        }
    }

    /// <summary>Marks an action as running; dispose when it ends.</summary>
    public IDisposable Acting()
    {
        Interlocked.Increment(ref busy);
        return new Release(this);
    }

    /// <summary>Waits while Saraj is paused. Returns at once when it isn't.</summary>
    public Task WaitUntilRunningAsync(CancellationToken cancellationToken)
    {
        Task wait;
        lock (gate)
        {
            wait = running.Task;
        }

        return wait.WaitAsync(cancellationToken);
    }

    /// <summary>Your mouse or keyboard input (never Saraj's own, which is tagged).</summary>
    public void UserInput(TimeSpan now)
    {
        lock (gate)
        {
            lastInput = now;
        }

        if (InTask(now))
        {
            Pause(PauseReason.YourInput);
        }
    }

    /// <summary>A key you pressed; Esc twice within a second stops Saraj.</summary>
    public void UserKey(TimeSpan now, bool isEscape)
    {
        var stop = false;
        lock (gate)
        {
            if (isEscape)
            {
                stop = escEsc.Press(now);
            }
            else
            {
                escEsc.OtherKey();
            }
        }

        if (stop && InTask(now))
        {
            Stop("you pressed Esc twice");
            return;
        }

        UserInput(now);
    }

    public void SpeechStarted()
    {
        lock (gate)
        {
            voiceEndedAt = null;
        }

        if (InTask(clock()))
        {
            Pause(PauseReason.YourVoice);
        }
    }

    public void SpeechEnded(TimeSpan now)
    {
        lock (gate)
        {
            if (Paused == PauseReason.YourVoice)
            {
                voiceEndedAt = now;
            }
        }
    }

    /// <summary>Called a few times a second: resumes after your voice, or after you've been idle if that's on.</summary>
    public void Tick(TimeSpan now)
    {
        var resume = false;
        lock (gate)
        {
            if (Paused == PauseReason.YourVoice && voiceEndedAt is { } ended && now - ended >= ResumeAfterVoice)
            {
                resume = true;
            }
            else if (Paused == PauseReason.YourInput && autoResumeAfter() is { } idle && now - lastInput >= idle)
            {
                resume = true;
            }
        }

        if (resume)
        {
            Continue();
        }
    }

    /// <summary>Continue button, Enter in the panel, or "continue" said aloud.</summary>
    public void Continue()
    {
        TaskCompletionSource release;
        lock (gate)
        {
            if (Paused == PauseReason.None)
            {
                return;
            }

            Paused = PauseReason.None;
            voiceEndedAt = null;
            release = running;
        }

        release.TrySetResult();
        Changed?.Invoke(this, PauseReason.None);
    }

    /// <summary>Stop button, Esc twice, the launch shortcut, or "stop" said aloud.</summary>
    public void Stop(string why)
    {
        StopRequested?.Invoke(this, why);
        Continue();
    }

    private void Pause(PauseReason reason)
    {
        lock (gate)
        {
            if (Paused != PauseReason.None)
            {
                // Typing while paused by voice turns it into a pause that waits for you.
                if (reason == PauseReason.YourInput)
                {
                    Paused = reason;
                    voiceEndedAt = null;
                }

                return;
            }

            Paused = reason;
            running = NewRunning(completed: false);
        }

        Changed?.Invoke(this, reason);
    }

    private static TaskCompletionSource NewRunning(bool completed)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (completed)
        {
            tcs.SetResult();
        }

        return tcs;
    }

    private sealed class Release(InputArbiter owner) : IDisposable
    {
        private int done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) == 0)
            {
                lock (owner.gate)
                {
                    owner.lastActed = owner.clock();
                }

                Interlocked.Decrement(ref owner.busy);
            }
        }
    }
}

/// <summary>What the review card asks you.</summary>
/// <param name="Check">The optional second check's note, shown on the card.</param>
/// <param name="NeedsClick">The second check had doubts: only Approve or Enter count, not a spoken yes or a snap.</param>
public sealed record ReviewRequest(string Summary, string Reason, string Rule, string? Check = null, bool NeedsClick = false);

/// <summary>The second check's view of an action that's about to be reviewed.</summary>
public sealed record SecondOpinion(VerdictKind Verdict, string Reason);

/// <summary>Tier 2: an optional check by a small, fast model, for reviewed actions only. Null when it can't answer.</summary>
public interface ISecondCheck
{
    Task<SecondOpinion?> CheckAsync(ReviewRequest request, string recentWords, CancellationToken cancellationToken);
}

/// <summary>Asks you to approve an action. The executor won't run a reviewed action without a yes.</summary>
public interface IReviewGate
{
    /// <summary>True for approve. Cancelled (stop, session end) counts as no.</summary>
    Task<bool> RequestAsync(ReviewRequest request, CancellationToken cancellationToken);
}
