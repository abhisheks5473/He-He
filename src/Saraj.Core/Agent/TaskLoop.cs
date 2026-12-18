namespace Saraj.Core.Agent;

/// <summary>What the task loop wants done when it's checked.</summary>
public enum TaskLoopStep
{
    /// <summary>Nothing to do now.</summary>
    Nothing,

    /// <summary>Send a fresh frame and remind the model to carry on (<see cref="TaskLoop.NudgeText"/>).</summary>
    Nudge,

    /// <summary>The user handed control back after taking over: send a fresh frame and <see cref="TaskLoop.ContinueText"/>.</summary>
    Resume,

    /// <summary>The model made no progress after the reminders; the task is dropped and the user told.</summary>
    GiveUpNoProgress,

    /// <summary>The task reached <see cref="TaskLoop.MaxSteps"/>; it's paused for the user to say carry on.</summary>
    GiveUpTooLong,
}

/// <summary>
/// Keeps a live task going. The live model only replies when something arrives (your words, typed text or a tool
/// result); a new screen frame doesn't start a reply. So when its turn ends part-way through a task, before it calls
/// task_done, nothing would happen until you spoke again. This loop notices that quiet, and Saraj then sends a fresh
/// frame and a short reminder to do the next step.
/// <para>
/// A task starts with the first tool call that changes something (a click, keys, an app opening) and ends when the
/// model calls task_done, you stop Saraj, or the session ends. When you speak or type during a task, reminders wait
/// until the model acts again, so asking a side question or saying "hold on" is never talked over. A turn that ends
/// with a question waits for your answer too. After <see cref="MaxNudgesInARow"/> reminders with no step taken, or
/// <see cref="MaxSteps"/> steps in one task, the loop gives up and says so. Thread-safe.
/// </para>
/// </summary>
public sealed class TaskLoop
{
    /// <summary>Reminders in a row without a tool call before the loop gives up.</summary>
    public const int MaxNudgesInARow = 2;

    /// <summary>Tool calls in one task before Saraj stops and asks you.</summary>
    public const int MaxSteps = 60;

    public const string NudgeText =
        "(Saraj, automatic) The task isn't finished yet: you haven't called task_done. The frame just sent shows the screen now. " +
        "Do the next step without waiting to be asked. If the task is finished, or you need the user, say so briefly and call task_done.";

    public const string ContinueText =
        "(Saraj, automatic) The user handed the mouse and keyboard back. The frame just sent shows the screen now: check what changed, " +
        "then carry on with the task.";

    /// <summary>Quiet after the model's turn ends (and its last tool result is back) before a reminder.</summary>
    public static readonly TimeSpan QuietAfterTurn = TimeSpan.FromSeconds(1.5);

    /// <summary>Quiet after a tool result goes back while the model's turn had already ended, in case it doesn't reply.</summary>
    public static readonly TimeSpan QuietAfterResult = TimeSpan.FromSeconds(4);

    /// <summary>A Continue this soon after you spoke was said aloud: the model heard it, so no reminder at once.</summary>
    public static readonly TimeSpan HeardContinue = TimeSpan.FromSeconds(5);

    /// <summary>While something blocks a reminder (Saraj still speaking, you talking), check again this often.</summary>
    public static readonly TimeSpan Recheck = TimeSpan.FromMilliseconds(500);

    private static readonly TimeSpan ResumeDelay = TimeSpan.FromMilliseconds(300);

    private readonly Lock gate = new();
    private bool active;
    private int steps;
    private int nudgesInARow;
    private int inFlight;
    private bool turnOpen;
    private bool waitingForUser;
    private bool resumePending;
    private TimeSpan? dueAt;
    private TimeSpan? userSpokeAt;

    /// <summary>A task is under way and the model hasn't called task_done.</summary>
    public bool Active
    {
        get
        {
            lock (gate)
            {
                return active;
            }
        }
    }

    /// <summary>Tool calls so far in this task.</summary>
    public int Steps
    {
        get
        {
            lock (gate)
            {
                return steps;
            }
        }
    }

    /// <summary>
    /// A tool call arrived. <paramref name="acting"/>: it changes something (starts a task). <paramref name="looking"/>:
    /// it only reads the screen (counts as progress during a task). Other tools (drawing, memory) are just tracked.
    /// </summary>
    public void ToolCalled(bool acting, bool looking)
    {
        lock (gate)
        {
            inFlight++;
            dueAt = null;
            if (acting)
            {
                active = true;
                waitingForUser = false;
            }

            if (active && (acting || looking))
            {
                steps++;
                nudgesInARow = 0;
            }
        }
    }

    /// <summary>A tool call's result went back to the model.</summary>
    public void ResultSent(TimeSpan now)
    {
        lock (gate)
        {
            inFlight = Math.Max(0, inFlight - 1);
            if (active && inFlight == 0 && !turnOpen && !waitingForUser)
            {
                dueAt = now + QuietAfterResult;
            }
        }
    }

    /// <summary>The model is replying (audio, words or a tool call): no reminder while it's busy.</summary>
    public void ModelActive()
    {
        lock (gate)
        {
            turnOpen = true;
            dueAt = null;
        }
    }

    /// <summary>The model's turn ended. <paramref name="saidThisTurn"/> is what it said in the turn, if anything.</summary>
    public void TurnComplete(TimeSpan now, string? saidThisTurn)
    {
        lock (gate)
        {
            turnOpen = false;
            if (!active || inFlight > 0 || waitingForUser)
            {
                return;
            }

            // A question for you ("Which one do you mean?") waits for your answer.
            if (saidThisTurn?.TrimEnd().EndsWith('?') == true)
            {
                waitingForUser = true;
                dueAt = null;
                return;
            }

            dueAt = now + QuietAfterTurn;
        }
    }

    /// <summary>You spoke or typed: the model answers you; reminders wait until it acts again.</summary>
    public void UserSpoke(TimeSpan now)
    {
        lock (gate)
        {
            userSpokeAt = now;
            if (active)
            {
                waitingForUser = true;
                dueAt = null;
                resumePending = false;
            }
        }
    }

    /// <summary>
    /// You handed control back after taking over the mouse or keyboard (Continue). If you said it aloud, the model heard
    /// you and replies itself; otherwise Saraj tells it.
    /// </summary>
    public void Continued(TimeSpan now)
    {
        lock (gate)
        {
            if (!active)
            {
                return;
            }

            waitingForUser = false;
            if (userSpokeAt is { } spoke && now - spoke < HeardContinue)
            {
                return;
            }

            resumePending = true;
            dueAt = now + ResumeDelay;
        }
    }

    /// <summary>The model called task_done, you stopped Saraj, or the session ended.</summary>
    public void End()
    {
        lock (gate)
        {
            active = false;
            steps = 0;
            nudgesInARow = 0;
            waitingForUser = false;
            resumePending = false;
            dueAt = null;
        }
    }

    /// <summary>The session ended: nothing is in flight any more either.</summary>
    public void Reset()
    {
        lock (gate)
        {
            End();
            inFlight = 0;
            turnOpen = false;
            userSpokeAt = null;
        }
    }

    /// <summary>
    /// What to do now. <paramref name="blocked"/>: something rules out a reminder at this moment (Saraj's reply is
    /// still playing, you're talking, actions are paused, a budget question is open); the check is put off.
    /// </summary>
    public TaskLoopStep Check(TimeSpan now, bool blocked)
    {
        lock (gate)
        {
            if (!active || dueAt is not { } due || now < due)
            {
                return TaskLoopStep.Nothing;
            }

            if (blocked || inFlight > 0 || turnOpen)
            {
                dueAt = blocked ? now + Recheck : null;
                return TaskLoopStep.Nothing;
            }

            dueAt = null;
            if (resumePending)
            {
                resumePending = false;
                nudgesInARow = 0;
                return TaskLoopStep.Resume;
            }

            if (steps >= MaxSteps)
            {
                End();
                return TaskLoopStep.GiveUpTooLong;
            }

            if (nudgesInARow >= MaxNudgesInARow)
            {
                End();
                return TaskLoopStep.GiveUpNoProgress;
            }

            nudgesInARow++;
            return TaskLoopStep.Nudge;
        }
    }
}
